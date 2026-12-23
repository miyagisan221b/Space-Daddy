using System.Diagnostics;

namespace SpaceDaddy.Core;

/// <param name="Left">How many files and folders wouldn't go, usually because a program is using them.</param>
/// <param name="WasStopped">Stopped part-way. What had gone by then stays gone.</param>
public sealed record Erased(int Left, bool WasStopped);

/// <summary>Deletes for good, without the Recycle Bin.</summary>
public static class Eraser
{
    private static readonly TimeSpan BetweenReports = TimeSpan.FromMilliseconds(100);
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    /// <param name="progress">How many bytes have gone so far.</param>
    public static Erased Erase(IReadOnlyList<string> paths, IProgress<long>? progress = null, CancellationToken cancel = default)
    {
        // The buttons never offer these. This makes sure nothing else can either.
        if (paths.FirstOrDefault(Protected.Covers) is { } needed) throw new ArgumentException($"Windows or your programs need {needed}.", nameof(paths));
        var left = 0;
        var bytes = 0L;
        var told = Stopwatch.StartNew();
        foreach (var path in paths)
        {
            var exact = Scanner.ExactName + path;
            if (Directory.Exists(exact)) Remove(new DirectoryInfo(exact));
            else if (File.Exists(exact)) Remove(new FileInfo(exact));
        }
        progress?.Report(bytes);
        return new(left, cancel.IsCancellationRequested);

        void Remove(FileSystemInfo thing)
        {
            if (cancel.IsCancellationRequested) return;
            try
            {
                var before = left;
                // A link is only the link. What it points to belongs somewhere else.
                if (thing is DirectoryInfo folder && !((folder.Attributes & FileAttributes.ReparsePoint) != 0 && Links.PointsElsewhere(folder.FullName)))
                    foreach (var inside in folder.EnumerateFileSystemInfos("*", Everything).ToList()) Remove(inside);
                if (left > before || cancel.IsCancellationRequested) return;

                var size = thing is FileInfo file ? file.Length : 0;
                if ((thing.Attributes & FileAttributes.ReadOnly) != 0) thing.Attributes &= ~FileAttributes.ReadOnly;
                thing.Delete();
                bytes += size;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Counted, so the caller can say that some of it is still there.
                left++;
            }
            if (told.Elapsed < BetweenReports) return;
            told.Restart();
            progress?.Report(bytes);
        }
    }
}
