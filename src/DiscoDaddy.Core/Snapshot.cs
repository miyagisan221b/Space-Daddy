using System.IO.Compression;
using System.Text.Json;

namespace DiscoDaddy.Core;

public sealed record Snapshot(string Drive, DateTimeOffset TakenAt, long TotalBytes, long FreeBytes, Dictionary<string, long> Folders)
{
    public const long SmallestFolder = 20L * 1024 * 1024;

    public static Snapshot From(FolderNode root, long totalBytes, long freeBytes, DateTimeOffset takenAt)
    {
        var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        Collect(root, folders);
        return new(root.Path, takenAt, totalBytes, freeBytes, folders);
    }

    /// <summary>Lets a saved check be browsed straight away. Folders under SmallestFolder are only in their parent's total.</summary>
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
        return top;
    }

    private static void Collect(FolderNode node, Dictionary<string, long> folders)
    {
        if (node.TotalBytes < SmallestFolder && node.Parent is not null) return;
        folders[node.Path] = node.TotalBytes;
        foreach (var child in node.Children) Collect(child, folders);
    }
}

public sealed class SnapshotStore(string folder)
{
    private const int KeepPerDrive = 90;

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
