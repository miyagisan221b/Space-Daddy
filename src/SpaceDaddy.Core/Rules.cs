using System.IO.Enumeration;

namespace SpaceDaddy.Core;

/// <summary>Folders directly inside Folder whose name matches, untouched for KeepDays, may be offered for clearing.</summary>
public sealed record KeepRule(string Name, string Folder, string Match, int KeepDays, string[]? AlwaysKeep = null)
{
    public const string Everything = "*";
    private const int LongestKeep = 3650;

    /// <summary>Why this rule can't be used, in plain words. Null when it's fine. A rule with a problem never offers anything.</summary>
    public string? Problem()
    {
        // The \\?\ and \\.\ forms would get around the list of protected folders.
        if (string.IsNullOrWhiteSpace(Folder) || !Path.IsPathFullyQualified(Folder) || Folder.StartsWith(@"\\?\") || Folder.StartsWith(@"\\.\")) return "Pick a folder to look in.";
        // A rule typed without KeepDays reads as 0, which would offer everything.
        if (KeepDays is < 1 or > LongestKeep) return $"Keep things for 1 to {LongestKeep} days.";
        if (string.IsNullOrWhiteSpace(Match)) return "Say which folders it covers.";

        var folder = RuleFinder.Tidied(Folder);
        if (Protected.IsNeeded(folder)) return "Windows or your programs need what's in there.";
        return Protected.Covers(folder) && Match.Trim('*', '?').Length == 0 ? "That's too much at once. Pick a folder inside it." : null;
    }
}

public sealed record Clearable(string Path, long Bytes, DateTime LastTouched, string RuleName);

public static class RuleFinder
{
    public static IReadOnlyList<Clearable> Find(IEnumerable<KeepRule> rules, DateTime now, CancellationToken cancel = default) =>
        [.. rules.SelectMany(r => Find(r, now, cancel)).DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase).OrderByDescending(c => c.Bytes)];

    /// <summary>Checked again right before clearing, because a project can start using a folder while the list is on screen.</summary>
    public static bool StillClearable(Clearable item, IEnumerable<KeepRule> rules, DateTime now) =>
        rules.Any(r => r.Name == item.RuleName && r.Problem() is null && Check(r, item.Path, now, default) is not null);

    // Works out things like "C:\Stuff\..", so they can't slip past the list of protected folders.
    internal static string Tidied(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static IEnumerable<Clearable> Find(KeepRule rule, DateTime now, CancellationToken cancel)
    {
        if (rule.Problem() is not null || !Directory.Exists(rule.Folder)) return [];
        try
        {
            return Directory.GetDirectories(Tidied(rule.Folder)).Select(f => Check(rule, f, now, cancel)).OfType<Clearable>();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            // Can't be listed, so there is nothing in it we could call safe to clear.
            return [];
        }
    }

    private static Clearable? Check(KeepRule rule, string folder, DateTime now, CancellationToken cancel)
    {
        var name = Path.GetFileName(folder);
        if (Protected.Covers(folder) || !Directory.Exists(folder) || !FileSystemName.MatchesSimpleExpression(rule.Match, name)) return null;
        if (rule.AlwaysKeep?.Contains(name, StringComparer.OrdinalIgnoreCase) == true) return null;

        var oldest = now - TimeSpan.FromDays(rule.KeepDays);
        var info = new DirectoryInfo(folder);
        var touched = info.LastWriteTime;
        var bytes = 0L;
        try
        {
            if (Links.PointsElsewhere(folder)) return null;
            foreach (var file in info.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
            {
                cancel.ThrowIfCancellationRequested();
                bytes += file.Length;
                if (file.LastWriteTime > touched) touched = file.LastWriteTime;
                if (file.CreationTime > touched) touched = file.CreationTime;
                if (touched > oldest) return null;
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            // A folder that can't be read in full can't be called safe to clear.
            return null;
        }
        return touched > oldest ? null : new(folder, bytes, touched, rule.Name);
    }
}
