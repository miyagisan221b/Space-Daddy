using System.IO;
using System.Windows.Media;
using DiscoDaddy.Core;

namespace DiscoDaddy.App;

/// <summary>One thing that takes up space: a folder, a big file, or a leftover total with no path.</summary>
public sealed record Spot(string Name, long Bytes, double Percent, Brush Colour, FolderNode? Folder = null, FolderNode? Owner = null, BigFile? File = null)
{
    public string? Path { get; } = Folder?.Path ?? (File is null ? null : System.IO.Path.Join(Owner?.Path, File.Name));
    public string SizeText { get; init; } = Words.Size(Bytes);
    public string Where { get; init; } = "";
    public string Spoken => $"{Name}, {SizeText}{(Folder is null ? "" : ", folder")}";
    public string Icon => Folder is not null ? "\uE8B7" : File is not null ? "\uE8A5" : "";

    /// <summary>Everything directly inside a folder, biggest first, adding up to the folder's own total.</summary>
    public static List<Spot> Inside(FolderNode node)
    {
        double total = Math.Max(1, node.TotalBytes);
        var known = node.Children.Select(c => (c.Name, Bytes: c.TotalBytes, Folder: (FolderNode?)c, File: (BigFile?)null))
            .Concat(node.BigFiles.Select(f => (f.Name, f.Bytes, Folder: (FolderNode?)null, File: (BigFile?)f)))
            .Where(t => t.Bytes > 0).OrderByDescending(t => t.Bytes)
            .Select((t, i) => new Spot(t.Name, t.Bytes, 100 * t.Bytes / total, Palette.Block(i), t.Folder, node, t.File)).ToList();

        var rest = node.TotalBytes - known.Sum(s => s.Bytes);
        if (rest > 0) known.Add(new("Smaller things", rest, 100 * rest / total, Palette.Rest));
        return [.. known.OrderByDescending(s => s.Bytes)];
    }

    public static Spot For(FolderNode folder, long total) => new(folder.Name, folder.TotalBytes, Share(folder.TotalBytes, total), Palette.Rest, folder, folder.Parent) { Where = folder.Parent?.Path ?? "" };

    public static Spot For(FolderNode owner, BigFile file, long total) => new(file.Name, file.Bytes, Share(file.Bytes, total), Palette.Rest, null, owner, file) { Where = owner.Path };

    /// <summary>Folders Windows or your programs need. The app shows them but won't offer to remove them.</summary>
    public bool IsProtected
    {
        get
        {
            if (Path is null || System.IO.Path.GetDirectoryName(Path) is null) return true;
            string[] never = [Folder(Environment.SpecialFolder.Windows), Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86), Folder(Environment.SpecialFolder.CommonApplicationData)];
            string[] notWhole = [@"C:\Users", Folder(Environment.SpecialFolder.UserProfile), Folder(Environment.SpecialFolder.LocalApplicationData), Folder(Environment.SpecialFolder.ApplicationData), System.IO.Path.Join(Folder(Environment.SpecialFolder.UserProfile), "AppData")];
            var top = Path[(System.IO.Path.GetPathRoot(Path)?.Length ?? 0)..].Split(System.IO.Path.DirectorySeparatorChar)[0];
            return never.Any(n => IsAtOrInside(Path, n)) || notWhole.Contains(Path, StringComparer.OrdinalIgnoreCase)
                || top.StartsWith('$') || top.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) || (File is not null && top.EndsWith(".sys", StringComparison.OrdinalIgnoreCase));

            static string Folder(Environment.SpecialFolder which) => Environment.GetFolderPath(which);
        }
    }

    public static bool IsAtOrInside(string path, string folder) =>
        path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path.Length == folder.Length || folder.EndsWith(System.IO.Path.DirectorySeparatorChar) || path[folder.Length] == System.IO.Path.DirectorySeparatorChar);

    private static double Share(long bytes, long total) => 100.0 * bytes / Math.Max(1, total);
}
