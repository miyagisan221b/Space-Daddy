namespace DiscoDaddy.Core;

public enum Mood { Fine, Watch, Act }

public sealed record Outlook(Mood Mood, int? DaysLeft, long? LostPerDay);

public static class Forecast
{
    private const long GB = 1024L * 1024 * 1024;
    private static readonly TimeSpan Window = TimeSpan.FromDays(8);
    private static readonly TimeSpan ShortestSpan = TimeSpan.FromHours(20);

    /// <param name="history">Oldest first.</param>
    public static Outlook For(long totalBytes, long freeBytes, DateTimeOffset now, IReadOnlyList<Snapshot> history)
    {
        long? lostPerDay = null;
        int? daysLeft = null;
        var first = history.FirstOrDefault(s => now - s.TakenAt <= Window);
        if (first is not null && now - first.TakenAt >= ShortestSpan)
        {
            lostPerDay = (long)((first.FreeBytes - freeBytes) / (now - first.TakenAt).TotalDays);
            if (lostPerDay >= GB) daysLeft = (int)(freeBytes / lostPerDay.Value);
        }

        var act = freeBytes < Math.Min(60 * GB, totalBytes / 10) || daysLeft < 7;
        var watch = freeBytes < Math.Min(150 * GB, totalBytes / 5) || daysLeft < 21;
        return new(act ? Mood.Act : watch ? Mood.Watch : Mood.Fine, daysLeft, lostPerDay);
    }
}
