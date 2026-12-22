namespace SpaceDaddy.Core;

public enum Mood { Fine, Watch, Act }

public sealed record Outlook(Mood Mood, int? DaysLeft, long? LostPerDay);

public static class Forecast
{
    private const long GB = 1024L * 1024 * 1024;
    public const int UsualLowGB = 60;
    private const double WatchFrom = 2.5;
    private static readonly TimeSpan Window = TimeSpan.FromDays(8);
    private static readonly TimeSpan ShortestSpan = TimeSpan.FromHours(20);

    /// <param name="history">Oldest first.</param>
    /// <param name="lowGB">Less free space than this needs doing something about. Small drives use a tenth of their size instead.</param>
    public static Outlook For(long totalBytes, long freeBytes, DateTimeOffset now, IReadOnlyList<Reading> history, int lowGB = UsualLowGB)
    {
        long? lostPerDay = null;
        int? daysLeft = null;
        var first = history.FirstOrDefault(s => now - s.TakenAt <= Window);
        if (first is not null && now - first.TakenAt >= ShortestSpan)
        {
            lostPerDay = (long)((first.FreeBytes - freeBytes) / (now - first.TakenAt).TotalDays);
            if (lostPerDay >= GB) daysLeft = (int)(freeBytes / lostPerDay.Value);
        }

        var act = freeBytes < Math.Min(lowGB * GB, totalBytes / 10) || daysLeft < 7;
        var watch = freeBytes < Math.Min((long)(WatchFrom * lowGB * GB), totalBytes / 5) || daysLeft < 21;
        return new(act ? Mood.Act : watch ? Mood.Watch : Mood.Fine, daysLeft, lostPerDay);
    }
}
