using System.IO.Enumeration;

namespace SpaceDaddy.Core;

/// <summary>Folders directly inside Folder whose name matches, untouched for KeepDays, may be offered for clearing.</summary>
public sealed record KeepRule(string Name, string Folder, string Match, int KeepDays, string[]? AlwaysKeep = null)
{
    // A rule typed without KeepDays reads as 0, which would offer everything. Better that it does nothing.
    public bool IsUsable => KeepDays >= 1;
}

public sealed record Clearable(string Path, long Bytes, DateTime LastTouched, string RuleName);

public static class RuleFinder
{
    public static IReadOnlyList<Clearable> Find(IEnumerable<KeepRule> rules, DateTime now) =>
        [.. rules.SelectMany(r => Find(r, now)).DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase).OrderByDescending(c => c.Bytes)];

    /// <summary>Checked again right before clearing, because a project can start using a folder while the list is on screen.</summary>
    public static bool StillClearable(Clearable item, IEnumerable<KeepRule> rules, DateTime now) =>
        rules.Any(r => r.Name == item.RuleName && Check(r, item.Path, now) is not null);

    private static IEnumerable<Clearable> Find(KeepRule rule, DateTime now) =>
        Directory.Exists(rule.Folder) ? Directory.GetDirectories(rule.Folder).Select(f => Check(rule, f, now)).OfType<Clearable>() : [];

    private static Clearable? Check(KeepRule rule, string folder, DateTime now)
    {
        var name = Path.GetFileName(folder);
        if (!rule.IsUsable || Protected.Covers(folder) || !Directory.Exists(folder) || !FileSystemName.MatchesSimpleExpression(rule.Match, name)) return null;
        if (rule.AlwaysKeep?.Contains(name, StringComparer.OrdinalIgnoreCase) == true || Links.PointsElsewhere(folder)) return null;

        var oldest = now - TimeSpan.FromDays(rule.KeepDays);
        var info = new DirectoryInfo(folder);
        var touched = info.LastWriteTime;
        var bytes = 0L;
        try
        {
            foreach (var file in info.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
            {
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
