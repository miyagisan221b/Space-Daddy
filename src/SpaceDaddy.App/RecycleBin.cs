using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Something in the Recycle Bin. Windows keeps the thing itself in one place, and a note of where it came from beside it.</summary>
public sealed record Binned(string Path, string Content, string Note);

/// <param name="Moved">What can be put back.</param>
/// <param name="WontFit">Left alone, because the bin can't take it.</param>
public sealed record BinResult(IReadOnlyList<Binned> Moved, IReadOnlyList<string> WontFit);

public static class RecycleBin
{
    private const uint EmptyQuietly = 0x1 | 0x2 | 0x4;
    private const int NoteHeader = 24;
    private static readonly TimeSpan ClockSlack = TimeSpan.FromSeconds(2);

    [StructLayout(LayoutKind.Sequential)]
    private struct BinInfo
    {
        public int StructSize;
        public long Bytes;
        public long Items;
    }

    /// <summary>Moves these to the bin in the background, without showing any of Windows' own windows.</summary>
    public static Task<BinResult> SendAsync(IReadOnlyList<string> paths, CancellationToken cancel = default) => SendAsync(paths, BinLimit.Of, cancel);

    internal static Task<BinResult> SendAsync(IReadOnlyList<string> paths, Func<string, long> limitOf, CancellationToken cancel = default) => InBackgroundAsync(() =>
    {
        var started = DateTime.UtcNow - ClockSlack;
        // One at a time, so one that won't fit doesn't stop the rest.
        var wontFit = paths.Where(p => !cancel.IsCancellationRequested && (IsTooBig(p) || !FileOperation.Recycle(p, cancel))).ToList();
        return new BinResult(AddedSince(paths, started), wontFit);

        bool IsTooBig(string path) => limitOf(path) is var limit && (limit <= 0 || Weight.IsOver(path, limit, cancel));
    });

    // Windows' file tools only work on this kind of thread.
    private static Task<T> InBackgroundAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        }) { IsBackground = true, Name = "Recycle Bin" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static IReadOnlyList<Binned> AddedSince(IReadOnlyList<string> paths, DateTime started)
    {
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

    /// <summary>Empties the bin on every drive. Ask first, because Windows won't.</summary>
    public static Task EmptyAsync() => InBackgroundAsync(() => SHEmptyRecycleBin(0, null, EmptyQuietly));

    [DllImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref BinInfo info);

    [DllImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(nint window, string? root, uint flags);

    [DllImport("shell32.dll")]
    private static extern void SHUpdateRecycleBinIcon();
}
