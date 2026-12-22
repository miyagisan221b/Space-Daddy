using System.IO;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>One thing that takes up space: a folder, a big file, or a leftover total with no path.</summary>
public sealed record Spot(string Name, long Bytes, double Percent, double Hue, FolderNode? Folder = null, FolderNode? Owner = null, BigFile? File = null)
{
    public string? Path { get; } = Folder?.Path ?? (File is null ? null : System.IO.Path.Join(Owner?.Path, File.Name));
    public string SizeText { get; init; } = Words.Size(Bytes);
    public string Where { get; init; } = "";
    public string Spoken => $"{Name}, {SizeText}{(Folder is null ? "" : ", folder")}";
    public Brush Colour => Path is null ? Palette.Rest : Palette.Solid(Hue, 0.75, 0.66, 1);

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

    public static Spot For(FolderNode folder, long total) => new(folder.Name, folder.TotalBytes, Share(folder.TotalBytes, total), Hues.Of(folder), folder, folder.Parent) { Where = folder.Parent?.Path ?? "" };

    public static Spot For(FolderNode owner, BigFile file, long total) => new(file.Name, file.Bytes, Share(file.Bytes, total), Hues.Of(owner), null, owner, file) { Where = owner.Path };

    /// <summary>The app shows it but won't offer to remove it.</summary>
    public bool IsProtected => Path is null || Protected.Covers(Path);

    private static double Share(long bytes, long total) => 100.0 * bytes / Math.Max(1, total);
}
