namespace SpaceDaddy.Core;

public sealed record Change(string Path, long Bytes)
{
    public string Label => FolderLabel.For(Path);
}

public static class Growth
{
    public const long SmallestChange = 1024L * 1024 * 1024;
    private const double MostOfIt = 0.6;
    private const int TooManyToList = 4;

    public static IReadOnlyList<Change> Grew(Snapshot before, Snapshot after, long smallest = SmallestChange) => Find(before, after, smallest, 1);

    public static IReadOnlyList<Change> Shrank(Snapshot before, Snapshot after, long smallest = SmallestChange) => Find(before, after, smallest, -1);

    private static List<Change> Find(Snapshot before, Snapshot after, long smallest, int sign)
    {
        var paths = before.Folders.Keys.Union(after.Folders.Keys, StringComparer.OrdinalIgnoreCase);
        var delta = paths.ToDictionary(p => p, p => sign * (after.Folders.GetValueOrDefault(p) - before.Folders.GetValueOrDefault(p)), StringComparer.OrdinalIgnoreCase);
        var children = delta.Keys.Where(p => Path.GetDirectoryName(p) is not null).ToLookup(p => Path.GetDirectoryName(p), StringComparer.OrdinalIgnoreCase);

        // Names the deepest folder that explains most of a change, so the answer is "Game > Logs" and not "C:\Code".
        List<Change> Walk(string path)
        {
            var inside = children[path].SelectMany(Walk).ToList();
            var own = delta[path];
            if (own < smallest || Path.GetDirectoryName(path) is null) return inside;
            if (inside.Count > 0 && FolderLabel.IsHub(path)) return inside;
            return inside.Count > TooManyToList || inside.Sum(c => c.Bytes) < own * MostOfIt ? [new(path, own)] : inside;
        }

        return delta.ContainsKey(after.Drive) ? [.. Walk(after.Drive).OrderByDescending(c => c.Bytes)] : [];
    }
}

public static class FolderLabel
{
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // Folders that only hold other things, longest first. Naming one explains nothing.
    private static readonly string[] Hubs =
    [
        Path.Combine(Profile, @"AppData\Local"), Path.Combine(Profile, @"AppData\Roaming"), Path.Combine(Profile, "AppData"), Profile,
        @"C:\Program Files (x86)\Steam\steamapps\common", @"C:\Code", @"C:\Program Files (x86)", @"C:\Program Files", @"C:\Users",
    ];

    public static bool IsHub(string path) => Hubs.Contains(path, StringComparer.OrdinalIgnoreCase);

    public static string For(string path)
    {
        var hub = Hubs.FirstOrDefault(h => path.StartsWith(h + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        var rest = hub is null ? path[(Path.GetPathRoot(path)?.Length ?? 0)..].TrimStart(Path.DirectorySeparatorChar) : path[(hub.Length + 1)..];
        return rest.Length == 0 ? path : rest.Replace(@"\", " › ");
    }
}
