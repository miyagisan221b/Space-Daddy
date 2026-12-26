namespace SpaceDaddy.Core;

/// <summary>What Windows or your programs need. The app shows these but never offers to remove them, by hand or by rule.</summary>
public static class Protected
{
    private static readonly string Profile = Folder(Environment.SpecialFolder.UserProfile);

    private static readonly string[] Always =
    [
        Folder(Environment.SpecialFolder.Windows), Folder(Environment.SpecialFolder.ProgramFiles),
        Folder(Environment.SpecialFolder.ProgramFilesX86), Folder(Environment.SpecialFolder.CommonApplicationData),
    ];

    // Things inside these are yours to remove, but never the whole folder.
    private static readonly string[] NotWhole =
    [
        Path.GetDirectoryName(Profile) ?? "", Profile, Path.Join(Profile, "AppData"),
        Folder(Environment.SpecialFolder.LocalApplicationData), Folder(Environment.SpecialFolder.ApplicationData),
    ];

    public static bool Covers(string path)
    {
        // There's no Recycle Bin over there, so the app only looks.
        if (OtherPc.Is(path)) return true;
        if (Path.GetDirectoryName(path) is null) return true;
        var top = path[(Path.GetPathRoot(path)?.Length ?? 0)..].Split(Path.DirectorySeparatorChar)[0];
        return IsNeeded(path) || NotWhole.Contains(path, StringComparer.OrdinalIgnoreCase)
            || top.StartsWith('$') || top.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) || top.EndsWith(".sys", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Belongs to Windows or to programs, all the way down.</summary>
    public static bool IsNeeded(string path) => Always.Any(a => a.Length > 0 && IsAtOrInside(path, a));

    public static bool IsAtOrInside(string path, string folder) =>
        path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path.Length == folder.Length || folder.EndsWith(Path.DirectorySeparatorChar) || path[folder.Length] == Path.DirectorySeparatorChar);

    private static string Folder(Environment.SpecialFolder which) => Environment.GetFolderPath(which);
}
