using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace SpaceDaddy.Core;

/// <param name="Files">Files of BigFile.Smallest or more. Missing from checks saved before version 2.</param>
/// <param name="FileCount">How many files there were, so the next check can say how far along it is. 0 when not known.</param>
/// <param name="Kinds">How much of each kind of file there was. Missing from older checks.</param>
public sealed record Snapshot(string Drive, DateTimeOffset TakenAt, long TotalBytes, long FreeBytes, Dictionary<string, long> Folders, Dictionary<string, long>? Files = null, long FileCount = 0, Dictionary<string, long>? Kinds = null)
{
    public const long SmallestFolder = 20L * 1024 * 1024;

    public static Snapshot From(FolderNode root, long totalBytes, long freeBytes, DateTimeOffset takenAt)
    {
        var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        Collect(root, folders, files);
        return new(root.Path, takenAt, totalBytes, freeBytes, folders, files, root.FileCount, root.Kinds);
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
        // Linux can have both "Film" and "film" in one folder. Here they count as one, so neither goes missing.
        folders[path] = folders.GetValueOrDefault(path) + node.TotalBytes;
        foreach (var file in node.BigFiles)
        {
            var name = Path.Join(path, file.Name);
            files[name] = files.GetValueOrDefault(name) + file.Bytes;
        }
        foreach (var child in node.Children) Collect(child, folders, files);
    }
}

/// <summary>Just the headline numbers of a check.</summary>
public sealed record Reading(DateTimeOffset TakenAt, long TotalBytes, long FreeBytes);

public sealed class SnapshotStore(string folder)
{
    private const int KeepPerDrive = 90;
    private const int HeadlineLength = 1024;
    private const string TimeFormat = "yyyyMMdd-HHmmss";
    private const string Ending = ".json.gz";

    public bool IsEmpty => !Directory.Exists(folder) || !Directory.EnumerateFiles(folder, "*" + Ending, SearchOption.AllDirectories).Any();

    /// <summary>Saving with the same TakenAt replaces that check.</summary>
    public void Save(Snapshot snapshot)
    {
        var home = FolderFor(snapshot.Drive);
        Directory.CreateDirectory(home);
        var file = Path.Combine(home, snapshot.TakenAt.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture) + Ending);
        // In two steps, so running out of space halfway can't leave half a file as the newest check.
        var half = file + ".new";
        try
        {
            using (var zip = new GZipStream(File.Create(half), CompressionLevel.Fastest)) JsonSerializer.Serialize(zip, snapshot);
            File.Move(half, file, true);
        }
        finally
        {
            File.Delete(half);
        }

        foreach (var old in Files(snapshot.Drive).SkipLast(KeepPerDrive)) File.Delete(old);
    }

    public Snapshot? Newest(string drive) => Files(drive).Reverse().Select(Read).OfType<Snapshot>().FirstOrDefault();

    /// <summary>The newest check that's at least this much older than the latest one, or the oldest there is. Null when there's nothing to compare with.</summary>
    public Snapshot? Before(string drive, TimeSpan age)
    {
        var files = Files(drive).ToList();
        if (files.Count < 2) return null;
        var latest = TimeOf(files[^1]);
        files.RemoveAt(files.Count - 1);
        var oldEnough = files.FindLastIndex(f => latest - TimeOf(f) >= age) + 1;
        return files.Take(oldEnough).Reverse().Concat(files.Skip(oldEnough)).Select(Read).OfType<Snapshot>().FirstOrDefault();
    }

    /// <summary>The headline numbers of every check, oldest first. Quick, because it only reads the start of each file.</summary>
    public IReadOnlyList<Reading> Readings(string drive) => [.. Files(drive).Select(ReadHeadline).OfType<Reading>()];

    /// <summary>The headline numbers of the newest check.</summary>
    public Reading? Latest(string drive) => Files(drive).Reverse().Select(ReadHeadline).OfType<Reading>().FirstOrDefault();

    private static DateTime TimeOf(string file) =>
        DateTime.TryParseExact(Path.GetFileName(file)[..^Ending.Length], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : DateTime.MinValue;

    private static Reading? ReadHeadline(string file)
    {
        try
        {
            using var zip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
            var start = new byte[HeadlineLength];
            var json = new Utf8JsonReader(start.AsSpan(0, zip.ReadAtLeast(start, start.Length, false)), false, default);
            DateTimeOffset? taken = null;
            long? total = null, free = null;
            while (taken is null || total is null || free is null)
            {
                if (!json.Read()) return null;
                if (json.TokenType != JsonTokenType.PropertyName || json.CurrentDepth != 1) continue;
                if (json.ValueTextEquals(nameof(Snapshot.TakenAt)) && json.Read()) taken = json.GetDateTimeOffset();
                else if (json.ValueTextEquals(nameof(Snapshot.TotalBytes)) && json.Read()) total = json.GetInt64();
                else if (json.ValueTextEquals(nameof(Snapshot.FreeBytes)) && json.Read()) free = json.GetInt64();
            }
            return new(taken.Value, total.Value, free.Value);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or EndOfStreamException or FormatException or InvalidOperationException)
        {
            // Half-written by a crash or power cut, like in Read.
            return null;
        }
    }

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
        return Directory.Exists(home) ? Directory.GetFiles(home, "*" + Ending).Order(StringComparer.Ordinal) : [];
    }

    // One letter for a drive in this PC, or something like "attic-pc~data" for one in another.
    private string FolderFor(string drive) => Path.Combine(folder, OtherPc.Is(drive) ? OtherPc.NameOf(drive) + OtherPc.PathThere(drive).Replace('/', '~') : drive[..1].ToUpperInvariant());
}
