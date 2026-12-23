using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;

namespace SpaceDaddy.App;

/// <summary>Hears which folders change on one drive. It never says what changed in them, only where to look.</summary>
public sealed partial class LiveDrive : IDisposable
{
    private const int WM_DEVICECHANGE = 0x0219;

    private readonly ConcurrentDictionary<string, byte> _changed = new(StringComparer.OrdinalIgnoreCase);
    private readonly FileSystemWatcher _watcher;
    private readonly SafeFileHandle? _drive;
    private readonly HwndSource? _window;
    private readonly nint _notice;
    private int _missed;
    private int _isGone;

    private LiveDrive(string root, HwndSource? window)
    {
        Root = root;
        _watcher = new(root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 64 * 1024,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
        };
        _watcher.Changed += (_, e) => Heard(e.FullPath);
        _watcher.Created += (_, e) => Heard(e.FullPath);
        _watcher.Deleted += (_, e) => Heard(e.FullPath);
        _watcher.Renamed += (_, e) => { Heard(e.OldFullPath); Heard(e.FullPath); };
        _watcher.Error += (_, e) => Interlocked.Exchange(ref e.GetException() is InternalBufferOverflowException ? ref _missed : ref _isGone, 1);
        _watcher.EnableRaisingEvents = true;

        if (window is null) return;
        // Watching keeps the drive in use, and Windows won't eject a drive that's in use. This asks to be told first.
        _window = window;
        _drive = CreateFile(root, 0, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, BackupSemantics, 0);
        var wanted = new DeviceNotice { Size = Marshal.SizeOf<DeviceNotice>(), Type = DeviceNotice.ForHandle, Handle = _drive.DangerousGetHandle() };
        _notice = _drive.IsInvalid ? 0 : RegisterDeviceNotification(window.Handle, ref wanted, 0);
        window.AddHook(OnMessage);
    }

    /// <summary>Raised after letting go, because the drive is being ejected or taken offline.</summary>
    public event Action? LetGo;

    public string Root { get; }

    /// <summary>The drive went away without warning.</summary>
    public bool IsGone => Volatile.Read(ref _isGone) == 1;

    internal nint Notice => _notice;

    internal bool CanHearEjecting => _notice != 0;

    /// <summary>Null when the drive can't be watched. Some network drives can't.</summary>
    public static LiveDrive? Watch(string root, HwndSource? window = null)
    {
        try
        {
            return new(root, window);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or Win32Exception)
        {
            return null;
        }
    }

    /// <summary>The folders that changed since last time.</summary>
    public IReadOnlyList<string> Take()
    {
        var folders = _changed.Keys.ToList();
        foreach (var folder in folders) _changed.TryRemove(folder, out _);
        return folders;
    }

    /// <summary>For a folder it's too soon to look at again.</summary>
    public void PutBack(string folder) => _changed[folder] = 0;

    /// <summary>True once after more happened than Windows could pass on.</summary>
    public bool HasMissedSome() => Interlocked.Exchange(ref _missed, 0) == 1;

    public void Dispose()
    {
        _watcher.Dispose();
        _window?.RemoveHook(OnMessage);
        if (_notice != 0) UnregisterDeviceNotification(_notice);
        _drive?.Dispose();
    }

    private void Heard(string path)
    {
        if (Path.GetDirectoryName(path) is { } folder) _changed[folder] = 0;
    }

    private nint OnMessage(nint window, int message, nint what, nint about, ref bool handled)
    {
        if (message != WM_DEVICECHANGE || about == 0 || !DeviceNotice.IsLeaving(what, about, _notice)) return 0;
        Dispose();
        LetGo?.Invoke();
        return 0;
    }

    private const int BackupSemantics = 0x02000000;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string name, uint access, FileShare share, nint security, FileMode mode, int flags, nint template);

    [LibraryImport("user32.dll", EntryPoint = "RegisterDeviceNotificationW", SetLastError = true)]
    private static partial nint RegisterDeviceNotification(nint window, ref DeviceNotice wanted, int flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterDeviceNotification(nint notice);
}

/// <summary>What Windows sends when something happens to a drive. It calls this DEV_BROADCAST_HANDLE.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DeviceNotice
{
    public const int ForHandle = 6;
    public const int WantsToLeave = 0x8001;
    public const int HasLeft = 0x8004;
    public const int Other = 0x8006;

    // Sent when something wants the whole volume to itself, such as detaching a virtual disk.
    public static readonly Guid Lock = new("50708874-c9af-11d1-8fef-00a0c9a06d32");
    public static readonly Guid Dismount = new("d16a55e8-1059-11d2-8ffd-00a0c9a06d32");

    public int Size;
    public int Type;
    public int Reserved;
    public nint Handle;
    public nint Notice;
    public Guid Event;
    public int NameOffset;
    public int Data;

    public static bool IsLeaving(nint what, nint about, nint notice)
    {
        if (what is not (WantsToLeave or HasLeft or Other) || Marshal.ReadInt32(about, sizeof(int)) != ForHandle) return false;
        var sent = Marshal.PtrToStructure<DeviceNotice>(about);
        return sent.Notice == notice && (what != Other || sent.Event == Lock || sent.Event == Dismount);
    }
}
