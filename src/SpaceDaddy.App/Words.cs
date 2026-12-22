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

    public static string When(DateTimeOffset when)
    {
        var local = when.LocalDateTime;
        var time = local.ToString("h:mm tt").ToLowerInvariant();
        return (DateTime.Today - local.Date).Days switch
        {
            0 => $"today at {time}",
            1 => $"yesterday at {time}",
            _ => $"{local:ddd d MMM} at {time}",
        };
    }
}
