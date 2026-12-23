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

    public static string Letter(string drive) => drive[..2];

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
