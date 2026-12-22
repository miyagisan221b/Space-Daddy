using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace SpaceDaddy.App;

/// <summary>Something in the Recycle Bin. Windows keeps the thing itself in one place, and a note of where it came from beside it.</summary>
public sealed record Binned(string Path, string Content, string Note);

public static class RecycleBin
{
    private const uint Delete = 3;
    // Undoable, no per-file questions, but do warn if Windows would delete for good because an item is too big for the bin.
    private const ushort Flags = 0x0040 | 0x0010 | 0x4000;
    private const ushort NoWindows = 0x0004 | 0x0400;

    private const int NoteHeader = 24;
    private static readonly TimeSpan ClockSlack = TimeSpan.FromSeconds(2);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Action;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BinInfo
    {
        public int StructSize;
        public long Bytes;
        public long Items;
    }

    /// <summary>Returns what can be put back. Without a window it stays silent.</summary>
    public static IReadOnlyList<Binned> Send(nint window, IReadOnlyList<string> paths)
    {
        var started = DateTime.UtcNow - ClockSlack;
        var operation = new FileOperation { Window = window, Action = Delete, From = string.Join('\0', paths) + "\0\0", Flags = window == 0 ? (ushort)(Flags | NoWindows) : Flags };
        _ = SHFileOperation(ref operation);

        var gone = new HashSet<string>(paths.Where(p => !Exists(p)), StringComparer.OrdinalIgnoreCase);
        return [.. gone.Select(p => Path.GetPathRoot(p)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(root => AddedSince(root, started)).Where(b => gone.Contains(b.Path))];
    }

    /// <summary>False when it has left the bin, or something new has its place.</summary>
    public static bool PutBack(Binned item)
    {
        if (Exists(item.Path) || !Exists(item.Content)) return false;
        try
        {
            if (Path.GetDirectoryName(item.Path) is { } home) Directory.CreateDirectory(home);
            if (Directory.Exists(item.Content)) Directory.Move(item.Content, item.Path);
            else File.Move(item.Content, item.Path);
            File.Delete(item.Note);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The caller says how many came back. Anything that didn't is still in the bin.
            return Exists(item.Path);
        }
        SHUpdateRecycleBinIcon();
        return true;
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Where the thing came from, as Windows wrote it down. Null when the note makes no sense.</summary>
    public static string? ReadNote(byte[] note)
    {
        if (note.Length < NoteHeader + sizeof(int)) return null;
        // Windows 10 and later write the length first. Older notes are a fixed size.
        var start = BitConverter.ToInt64(note) switch { 2 => NoteHeader + sizeof(int), 1 => NoteHeader, _ => note.Length };
        var path = Encoding.Unicode.GetString(note, start, note.Length - start).Split('\0')[0];
        return path.Length == 0 ? null : path;
    }

    /// <summary>Other programs use the bin too, so a note can vanish or be in use just as we get to it. Then it can't be offered for Undo, but the rest can.</summary>
    internal static string? ReadNoteAt(string file)
    {
        try
        {
            return ReadNote(File.ReadAllBytes(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static List<Binned> AddedSince(string root, DateTime started)
    {
        if (WindowsIdentity.GetCurrent().User?.Value is not { } me) return [];
        var bin = new DirectoryInfo(Path.Combine(root, "$Recycle.Bin", me));
        if (!bin.Exists) return [];
        return [.. bin.EnumerateFiles("$I*").Where(n => n.LastWriteTimeUtc >= started).OrderByDescending(n => n.LastWriteTimeUtc)
            .Select(n => ReadNoteAt(n.FullName) is { } path ? new Binned(path, Path.Combine(bin.FullName, "$R" + n.Name[2..]), n.FullName) : null)
            .OfType<Binned>().DistinctBy(b => b.Path, StringComparer.OrdinalIgnoreCase)];
    }

    public static long Size()
    {
        var info = new BinInfo { StructSize = Marshal.SizeOf<BinInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? info.Bytes : 0;
    }

    /// <summary>Windows asks its own "are you sure" first.</summary>
    public static void Empty(nint window) => _ = SHEmptyRecycleBin(window, null, 0);

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref FileOperation operation);

    [DllImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref BinInfo info);

    [DllImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(nint window, string? root, uint flags);

    [DllImport("shell32.dll")]
    private static extern void SHUpdateRecycleBinIcon();
}
