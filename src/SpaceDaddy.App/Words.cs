using SpaceDaddy.Core;

namespace SpaceDaddy.App;

public static class Words
{
    private const double GB = 1024d * 1024 * 1024;

    public static string Size(long bytes) => bytes switch
    {
        >= (long)(1000 * GB) => $"{bytes / GB / 1024:0.0} TB",
        >= (long)(10 * GB) => $"{bytes / GB:0} GB",
        >= (long)GB => $"{bytes / GB:0.0} GB",
        >= 1024 * 1024 => $"{bytes / 1024d / 1024:0} MB",
        _ => "under 1 MB",
    };

    /// <summary>"3 folders", "1 file" or "3 folders and 1 file".</summary>
    public static string Count(IReadOnlyCollection<Clearable> things)
    {
        var files = things.Count(t => t.IsFile);
        string[] parts = [Many(things.Count - files, "folder"), Many(files, "file")];
        return string.Join(" and ", parts.Where(p => p.Length > 0));

        static string Many(int count, string what) => count switch { 0 => "", 1 => $"1 {what}", _ => $"{count:N0} {what}s" };
    }

    /// <summary>What to call a drive: "C:", or "attic-pc /data" for one in another PC. The one Linux itself is on just gets the PC's name.</summary>
    public static string Letter(string drive) => !OtherPc.Is(drive) ? drive[..2]
        : OtherPc.PathThere(drive) is { Length: > 1 } folder ? $"{OtherPc.NameOf(drive)} {folder}" : OtherPc.NameOf(drive);

    /// <summary>The same, when it's already clear which PC it's in: "C:", "/data" or "Main drive".</summary>
    public static string Short(string drive) => !OtherPc.Is(drive) ? drive[..2] : OtherPc.PathThere(drive) is { Length: > 1 } folder ? folder : "Main drive";

    /// <summary>A path the way people would write it.</summary>
    public static string Place(string path) => OtherPc.Is(path) ? $"{OtherPc.PathThere(path)} on {OtherPc.NameOf(path)}" : path;

    public static string DaysLeft(int days) => days switch
    {
        0 => "Could be full today",
        1 => "About 1 day left",
        < 60 => $"About {days} days left",
        _ => "Months left",
    };

    public static string Describe(Outlook outlook) => outlook switch
    {
        { DaysLeft: { } days } => DaysLeft(days),
        { Mood: Mood.Act } => "Nearly full",
        { Mood: Mood.Watch } => "Getting low",
        { LostPerDay: null } => "Fine for now",
        _ => "Fine and steady",
    };

    public static string Time(DateTimeOffset when) => when.LocalDateTime.ToString("h:mm tt").ToLowerInvariant();

    public static string When(DateTimeOffset when)
    {
        var local = when.LocalDateTime;
        var time = Time(when);
        return (DateTime.Today - local.Date).Days switch
        {
            0 => $"today at {time}",
            1 => $"yesterday at {time}",
            _ => $"{local:ddd d MMM} at {time}",
        };
    }
}
