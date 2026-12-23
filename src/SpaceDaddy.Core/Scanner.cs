using System.IO.Enumeration;
using System.Threading.Channels;

namespace SpaceDaddy.Core;

public sealed record ScanProgress(long Files, long Bytes);

/// <param name="Fresh">The folder's own files, and the folders in it that weren't known before.</param>
/// <param name="Folders">The names of all the folders in it.</param>
public sealed record Glance(FolderNode Fresh, IReadOnlySet<string> Folders);

public static class Scanner
{
    // More than this is hardly faster, and makes Windows stall for a second or two at a time, in every program.
    private const int Workers = 3;
    private const int ProgressEveryFolders = 2000;

    // Without this prefix Windows trims a trailing dot or space from a name, so a folder called "x." opens its parent and never ends.
    internal const string ExactName = @"\\?\";

    private const FileAttributes OnlineOnly = (FileAttributes)0x00400000 | FileAttributes.Offline;

    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        BufferSize = 64 * 1024,
    };

    // Name is only filled in for folders and big files. Naming every small file would cost most of the memory.
    private readonly record struct Entry(string? Name, bool IsFolder, long Bytes, bool IsReparse, int Kind);

    public static async Task<FolderNode> ScanAsync(string root, IProgress<ScanProgress>? progress = null, CancellationToken cancel = default)
    {
        var top = new FolderNode(root, null);
        var queue = Channel.CreateUnbounded<FolderNode>();
        long pending = 1, folders = 0, files = 0, bytes = 0;
        queue.Writer.TryWrite(top);

        async Task<long[]> WorkAsync()
        {
            var mine = new long[Kinds.Count];
            await foreach (var node in queue.Reader.ReadAllAsync(cancel).ConfigureAwait(false))
            {
                cancel.ThrowIfCancellationRequested();
                Read(node, mine);
                Interlocked.Add(ref pending, node.Children.Length);
                foreach (var child in node.Children) queue.Writer.TryWrite(child);

                var filesSoFar = Interlocked.Add(ref files, node.FileCount);
                var bytesSoFar = Interlocked.Add(ref bytes, node.OwnBytes);
                if (Interlocked.Increment(ref folders) % ProgressEveryFolders == 0) progress?.Report(new(filesSoFar, bytesSoFar));
                if (Interlocked.Decrement(ref pending) == 0) queue.Writer.Complete();
            }
            return mine;
        }

        var kinds = await Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => Task.Run(WorkAsync, cancel))).ConfigureAwait(false);
        top.AddUp();
        top.Kinds = Enumerable.Range(0, Kinds.Count).ToDictionary(Kinds.NameOf, kind => kinds.Sum(worker => worker[kind]));
        return top;
    }

    /// <summary>Looks at one folder again without reading the folders inside it that are already known.</summary>
    /// <returns>Null when it can't be read, or has gone.</returns>
    public static Glance? LookAt(string path, IReadOnlySet<string> known)
    {
        var kinds = new long[Kinds.Count];
        var fresh = new FolderNode(path, null);
        Read(fresh, kinds);
        if (fresh.Unreadable) return null;

        var folders = fresh.Children.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        fresh.Children = [.. fresh.Children.Where(c => !known.Contains(c.Name))];
        var waiting = new Stack<FolderNode>(fresh.Children);
        while (waiting.TryPop(out var node))
        {
            Read(node, kinds);
            foreach (var child in node.Children) waiting.Push(child);
        }
        fresh.AddUp();
        return new(fresh, folders);
    }

    private static void Read(FolderNode node, long[] kinds)
    {
        var path = ExactName + node.Path;
        var children = new List<FolderNode>();
        var bigFiles = new List<BigFile>();
        try
        {
            var entries = new FileSystemEnumerable<Entry>(path, (ref FileSystemEntry e) => new Entry(
                e.IsDirectory || e.Length >= BigFile.Smallest ? e.FileName.ToString() : null,
                e.IsDirectory,
                e.IsDirectory || (e.Attributes & OnlineOnly) != 0 ? 0 : e.Length,
                (e.Attributes & FileAttributes.ReparsePoint) != 0,
                e.IsDirectory ? 0 : Kinds.IndexOf(e.FileName)), Options);

            foreach (var entry in entries)
            {
                if (!entry.IsFolder)
                {
                    if (entry.Name is not null && entry.Bytes > 0) bigFiles.Add(new(entry.Name, entry.Bytes));
                    node.OwnBytes += entry.Bytes;
                    node.FileCount++;
                    kinds[entry.Kind] += entry.Bytes;
                }
                else if (entry.Name is not null && (!entry.IsReparse || !Links.PointsElsewhere(Path.Join(path, entry.Name))))
                {
                    children.Add(new FolderNode(entry.Name, node));
                }
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            // Normal for system folders and folders deleted mid-scan; the screen shows the shortfall as "Hidden by Windows".
            node.Unreadable = true;
        }
        node.Children = [.. children];
        node.BigFiles = [.. bigFiles];
    }
}
