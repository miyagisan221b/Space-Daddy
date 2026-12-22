using System.IO.Compression;
using System.Text.Json;

namespace SpaceDaddy.Core;

/// <param name="Files">Files of BigFile.Smallest or more. Missing from checks saved before version 2.</param>
/// <param name="FileCount">How many files there were, so the next check can say how far along it is. 0 when not known.</param>
public sealed record Snapshot(string Drive, DateTimeOffset TakenAt, long TotalBytes, long FreeBytes, Dictionary<string, long> Folders, Dictionary<string, long>? Files = null, long FileCount = 0)
{
    public const long SmallestFolder = 20L * 1024 * 1024;

    public static Snapshot From(FolderNode root, long totalBytes, long freeBytes, DateTimeOffset takenAt)
    {
        var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        Collect(root, folders, files);
        return new(root.Path, takenAt, totalBytes, freeBytes, folders, files, root.FileCount);
    }

    /// <summary>Lets a saved check be browsed straight away. Smaller folders and files are only in their parent's total.</summary>
    public FolderNode ToTree()
    {
        var top = new FolderNode(Drive, null) { TotalBytes = Folders.GetValueOrDefault(Drive) };
        var nodes = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase) { [Drive] = top };
        foreach (var (path, bytes) in Folders.OrderBy(f => f.Key.Length))
        {
            if (Path.GetDirectoryName(path) is { } above && nodes.TryGetValue(above, out var parent))
                nodes[path] = new FolderNode(Path.GetFileName(path), parent) { TotalBytes = bytes };
        }
        foreach (var family in nodes.Values.Where(n => n.Parent is not null).GroupBy(n => n.Parent))
            if (family.Key is { } parent) parent.Children = [.. family];
        foreach (var family in (Files ?? []).GroupBy(f => Path.GetDirectoryName(f.Key) ?? Drive, StringComparer.OrdinalIgnoreCase))
            if (nodes.TryGetValue(family.Key, out var folder)) folder.BigFiles = [.. family.Select(f => new BigFile(Path.GetFileName(f.Key), f.Value))];
        return top;
    }

    private static void Collect(FolderNode node, Dictionary<string, long> folders, Dictionary<string, long> files)
    {
        if (node.TotalBytes < SmallestFolder && node.Parent is not null) return;
        var path = node.Path;
        folders[path] = node.TotalBytes;
        foreach (var file in node.BigFiles) files[Path.Join(path, file.Name)] = file.Bytes;
        foreach (var child in node.Children) Collect(child, folders, files);
    }
}

public sealed class SnapshotStore(string folder)
{
    private const int KeepPerDrive = 90;

    public bool IsEmpty => !Directory.Exists(folder) || !Directory.EnumerateFiles(folder, "*.json.gz", SearchOption.AllDirectories).Any();

    /// <summary>Saving with the same TakenAt replaces that check.</summary>
    public void Save(Snapshot snapshot)
    {
        var home = FolderFor(snapshot.Drive);
        Directory.CreateDirectory(home);
        var file = Path.Combine(home, $"{snapshot.TakenAt.UtcDateTime:yyyyMMdd-HHmmss}.json.gz");
        using (var zip = new GZipStream(File.Create(file), CompressionLevel.Fastest)) JsonSerializer.Serialize(zip, snapshot);

        foreach (var old in Files(snapshot.Drive).SkipLast(KeepPerDrive)) File.Delete(old);
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<Snapshot> Load(string drive, int newest = 10) => [.. Files(drive).TakeLast(newest).Select(Read).OfType<Snapshot>()];

    private static Snapshot? Read(string file)
    {
        try
        {
            using var zip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
            var raw = JsonSerializer.Deserialize<Snapshot>(zip);
            return raw is null ? null : raw with { Folders = new(raw.Folders, StringComparer.OrdinalIgnoreCase) };
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or EndOfStreamException)
        {
            // Half-written by a crash or power cut. One lost night is fine.
            return null;
        }
    }

    private IEnumerable<string> Files(string drive)
    {
        var home = FolderFor(drive);
        return Directory.Exists(home) ? Directory.GetFiles(home, "*.json.gz").Order(StringComparer.Ordinal) : [];
    }

    private string FolderFor(string drive) => Path.Combine(folder, drive[..1].ToUpperInvariant());
}
