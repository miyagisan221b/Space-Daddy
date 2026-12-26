using System.IO;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>One thing that takes up space: a folder, a big file, or a leftover total with no path.</summary>
public sealed record Spot(string Name, long Bytes, double Percent, double Hue, FolderNode? Folder = null, FolderNode? Owner = null, BigFile? File = null)
{
    private const double KindHue = 192;

    public string? Path { get; } = Folder?.Path ?? (File is null ? null : System.IO.Path.Join(Owner?.Path, File.Name));
    public string SizeText { get; init; } = Words.Size(Bytes);
    public string Where { get; init; } = "";

    /// <summary>A drive on a PC that isn't answering, so this is how it was last time.</summary>
    public bool IsAway { get; init; }

    /// <summary>Set when this stands for a kind of file, not one thing on the disk.</summary>
    public string? Kind { get; init; }
    public string Spoken => $"{Name}, {SizeText}{(Folder is null ? "" : ", folder")}";
    public Brush Colour => Path is null && Kind is null ? Palette.Rest : Palette.Solid(Hue, 0.75, 0.66, 1);

    /// <summary>Everything directly inside a folder, biggest first, adding up to the folder's own total.</summary>
    public static List<Spot> Inside(FolderNode node)
    {
        double total = Math.Max(1, node.TotalBytes);
        var known = node.Children.Select(c => (c.Name, Bytes: c.TotalBytes, Folder: (FolderNode?)c, File: (BigFile?)null))
            .Concat(node.BigFiles.Select(f => (f.Name, f.Bytes, Folder: (FolderNode?)null, File: (BigFile?)f)))
            .Where(t => t.Bytes > 0).OrderByDescending(t => t.Bytes)
            .Select((t, i) => new Spot(t.Name, t.Bytes, 100 * t.Bytes / total, Hues.ForChild(node, i, t.Folder), t.Folder, node, t.File)).ToList();

        var rest = node.TotalBytes - known.Sum(s => s.Bytes);
        if (rest > 0) known.Add(new("Smaller things", rest, 100 * rest / total, 0));
        return [.. known.OrderByDescending(s => s.Bytes)];
    }

    public static Spot For(FolderNode folder, long total) => new(folder.Name, folder.TotalBytes, Share(folder.TotalBytes, total), Hues.Of(folder), folder, folder.Parent) { Where = folder.Parent is { } parent ? Words.Place(parent.Path) : "" };

    public static Spot For(FolderNode owner, BigFile file, long total) => new(file.Name, file.Bytes, Share(file.Bytes, total), Hues.Of(owner), null, owner, file) { Where = Words.Place(owner.Path) };

    /// <summary>The folder or big file at this path, wherever it is on the drive. Null when it isn't there.</summary>
    public static Spot? At(FolderNode drive, string path)
    {
        var nearest = drive.Nearest(path);
        if (path.Equals(nearest.Path, StringComparison.OrdinalIgnoreCase)) return For(nearest, drive.TotalBytes);
        return nearest.BigFiles.FirstOrDefault(f => path.Equals(System.IO.Path.Join(nearest.Path, f.Name), StringComparison.OrdinalIgnoreCase)) is { } file ? For(nearest, file, drive.TotalBytes) : null;
    }

    public static Spot For(string kind, long bytes, long total) => new(kind, bytes, Share(bytes, total), KindHue) { Kind = kind, Where = Kinds.HintFor(kind) };

    /// <summary>Leaves out anything that's inside something else here, so nothing gets counted or moved twice.</summary>
    public static List<Spot> Outermost(IEnumerable<Spot> spots)
    {
        var all = spots.Where(s => s.Path is not null).DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var paths = all.Select(s => s.Path).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. all.Where(s => !Above(s.Path).Any(paths.Contains))];

        static IEnumerable<string> Above(string? path)
        {
            for (var at = System.IO.Path.GetDirectoryName(path); at is not null; at = System.IO.Path.GetDirectoryName(at)) yield return at;
        }
    }

    /// <summary>The app shows it but won't offer to remove it.</summary>
    public bool IsProtected => Path is null || Protected.Covers(Path);

    private static double Share(long bytes, long total) => 100.0 * bytes / Math.Max(1, total);
}
