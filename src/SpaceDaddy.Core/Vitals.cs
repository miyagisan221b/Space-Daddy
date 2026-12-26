namespace SpaceDaddy.Core;

/// <summary>One graphics card at one moment.</summary>
/// <param name="Percent">Null when it's asleep, or can't be read.</param>
public sealed record GpuVitals(string Name, double? Percent, bool IsAsleep = false);

/// <summary>How hard a PC is working at one moment. Anything that couldn't be read is null, never zero.</summary>
/// <param name="Cpu">0 to 100, for all its cores together.</param>
public sealed record Vitals(DateTimeOffset TakenAt, double? Cpu, IReadOnlyList<GpuVitals> Gpus, long? MemoryUsed, long? MemoryTotal)
{
    /// <summary>The busiest graphics card. Null when none can be read.</summary>
    public double? Gpu => Gpus.Max(g => g.Percent);

    /// <summary>True when there are graphics cards and all of them are asleep.</summary>
    public bool IsGpuAsleep => Gpus.Count > 0 && Gpus.All(g => g.IsAsleep);

    public double? Memory => MemoryTotal > 0 ? 100.0 * MemoryUsed / MemoryTotal : null;
}

/// <summary>The average and the highest over a stretch of time, 0 to 100.</summary>
public readonly record struct Level(double Average, double Peak)
{
    /// <summary>Null when there's nothing to go on.</summary>
    public static Level? Of(IEnumerable<double?> values)
    {
        var known = values.OfType<double>().ToList();
        return known.Count == 0 ? null : new(known.Average(), known.Max());
    }

    /// <summary>Several stretches made into one longer one.</summary>
    public static Level? Of(IEnumerable<Level?> levels)
    {
        var known = levels.OfType<Level>().ToList();
        return known.Count == 0 ? null : new(known.Average(l => l.Average), known.Max(l => l.Peak));
    }
}

/// <summary>A minute or an hour of a PC's history.</summary>
/// <param name="Start">In UTC.</param>
public sealed record Stretch(DateTime Start, Level? Cpu, Level? Gpu, Level? Memory, long? MemoryTotal)
{
    public static Stretch Of(DateTime start, IReadOnlyCollection<Vitals> readings) =>
        new(start, Level.Of(readings.Select(r => r.Cpu)), Level.Of(readings.Select(r => r.Gpu)), Level.Of(readings.Select(r => r.Memory)), readings.Max(r => r.MemoryTotal));

    public static Stretch Of(DateTime start, IReadOnlyCollection<Stretch> parts) =>
        new(start, Level.Of(parts.Select(p => p.Cpu)), Level.Of(parts.Select(p => p.Gpu)), Level.Of(parts.Select(p => p.Memory)), parts.Max(p => p.MemoryTotal));

    public static DateTime MinuteOf(DateTime time) => new(time.Ticks - time.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);

    public static DateTime HourOf(DateTime time) => new(time.Ticks - time.Ticks % TimeSpan.TicksPerHour, DateTimeKind.Utc);
}

/// <summary>Gathers readings and hands back each minute once it's over.</summary>
public sealed class MinuteMaker
{
    private readonly List<Vitals> _readings = [];
    private DateTime _minute;

    /// <returns>The minute that just ended, or null while it's still going.</returns>
    public Stretch? Add(Vitals reading)
    {
        var minute = Stretch.MinuteOf(reading.TakenAt.UtcDateTime);
        var ended = _readings.Count > 0 && minute != _minute ? Stretch.Of(_minute, _readings) : null;
        if (ended is not null) _readings.Clear();
        _minute = minute;
        _readings.Add(reading);
        return ended;
    }
}
