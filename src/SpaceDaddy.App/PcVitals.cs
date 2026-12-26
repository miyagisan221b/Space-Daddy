using System.ComponentModel;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

public enum PcState
{
    /// <summary>Nobody has asked for its readings.</summary>
    Off,
    Asking,
    Live,
    /// <summary>It just went quiet. The last reading still shows, but faded.</summary>
    Lost,
    Away,
    /// <summary>It's on, but wouldn't let us in, or isn't a Linux PC.</summary>
    Trouble,
}

public enum Metric { Cpu, Gpu, Memory }

/// <summary>One PC in the System view: how it's doing now and over the last ten minutes.</summary>
public sealed class PcVitals(string pc) : INotifyPropertyChanged
{
    public static readonly TimeSpan RecentTime = TimeSpan.FromMinutes(10);
    // Long enough that a short burst doesn't set it off.
    private static readonly TimeSpan BusyTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SortTime = TimeSpan.FromSeconds(30);
    private const double Busy = 90;
    private const int EnoughToJudge = 5;

    private readonly List<Vitals> _recent = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Empty for this PC.</summary>
    public string Pc { get; } = pc;

    /// <summary>The name exactly as SSH knows it.</summary>
    public string SshName { get; init; } = pc;
    public string Name => SpaceDaddy.App.Pc.Name(Pc);
    public int DriveCount { get; set => Change(ref field, value); }

    /// <summary>The one whose details are showing.</summary>
    public bool IsPicked { get; set => Change(ref field, value); }

    /// <summary>A line to go over this one in the list. Usually empty.</summary>
    public string Heading { get; set => Change(ref field, value); } = "";
    public PcState State { get; private set; }
    public DateTimeOffset? LastSeen { get; set; }
    public string Problem { get; private set; } = "";
    public Vitals? Now => _recent.Count > 0 && State is PcState.Live or PcState.Lost ? _recent[^1] : null;
    public IReadOnlyList<Vitals> Recent => _recent;

    public bool IsLive => State == PcState.Live;
    public bool IsOff => State == PcState.Off;
    public bool HasReading => Now is not null;
    public double Fade => State == PcState.Lost ? 0.45 : 1;
    public string DrivesText => SpaceDaddy.App.Pc.Count(DriveCount);
    public string CpuText => TextOf(Metric.Cpu);
    public string GpuText => TextOf(Metric.Gpu);
    public string MemoryText => TextOf(Metric.Memory);
    public double CpuShare => Of(Metric.Cpu) / 100 ?? 0;
    public double GpuShare => Of(Metric.Gpu) / 100 ?? 0;
    public double MemoryShare => Of(Metric.Memory) / 100 ?? 0;
    public Brush CpuInk => InkOf(Metric.Cpu);
    public Brush GpuInk => InkOf(Metric.Gpu);
    public Brush MemoryInk => InkOf(Metric.Memory);
    public string GpuNote => Now is not { } now ? "" : now.IsGpuAsleep ? "Saving power" : now.Gpu is null ? "No reading" : now.Gpus.Count > 1 ? $"Busiest of {now.Gpus.Count}" : "";
    public string MemoryNote => Now is { MemoryUsed: { } used, MemoryTotal: { } total } ? $"{Words.Size(used)} of {Words.Size(total)}" : "";

    public double CpuPercent => Of(Metric.Cpu) ?? 0;
    public string ChipText => HasReading ? $"CPU {CpuText}" : StateText;
    public Brush ChipInk => Worry.Length > 0 || State == PcState.Trouble ? Palette.Act : Palette.Quiet;
    public Brush ChipColour => !HasReading ? Palette.Rest : IsHigh(Metric.Cpu) ? Palette.Act : SystemView.CpuBrush;

    public string StateText => State switch
    {
        PcState.Off => "Readings off",
        PcState.Asking => "Connecting",
        PcState.Live => "Live",
        PcState.Lost => "Not answering",
        PcState.Away => "Offline",
        _ => "Can't connect",
    };

    public Brush StateInk => State switch { PcState.Live => Palette.Fine, PcState.Trouble => Palette.Act, _ => Palette.Quiet };

    public string SeenText => State is PcState.Live && LastSeen is { } now ? now.LocalDateTime.ToString("h:mm:ss tt").ToLowerInvariant()
        : State is PcState.Off or PcState.Asking ? "" : LastSeen is { } seen ? $"Last seen {Words.When(seen)}" : "Never seen";

    /// <summary>What to say in place of the readings, when there are none.</summary>
    public string Why => HasReading ? "" : State switch
    {
        PcState.Off => "Pick it to turn them on.",
        PcState.Asking => "Connecting.",
        PcState.Trouble => Problem,
        PcState.Away => SeenText,
        _ => "",
    };

    /// <summary>What needs a look, in a word or two. Usually nothing.</summary>
    public string Worry => !IsLive ? "" : IsHigh(Metric.Memory) ? "Memory nearly full" : IsHigh(Metric.Cpu) ? "CPU busy" : IsHigh(Metric.Gpu) ? "GPU busy" : "";

    public string Spoken => HasReading ? $"{Name}, {StateText}, CPU {CpuText}, GPU {GpuText}, memory {MemoryText}{(Worry.Length > 0 ? $", {Worry}" : "")}" : $"{Name}, {StateText}{(Why.Length > 0 ? $", {Why}" : "")}";

    public double? Of(Metric metric) => Of(Now, metric);

    public static double? Of(Vitals? reading, Metric metric) => metric switch { Metric.Cpu => reading?.Cpu, Metric.Gpu => reading?.Gpu, _ => reading?.Memory };

    /// <summary>Evened out over half a minute, so a sorted list doesn't shuffle on every reading.</summary>
    public double? ForSorting(Metric metric) => IsLive ? Average(metric, SortTime) : null;

    /// <summary>Unknown is never shown as 0.</summary>
    public string TextOf(Metric metric) => Now is not { } now ? "" : Of(now, metric) is { } percent ? $"{Math.Round(percent):0}%"
        : metric == Metric.Gpu && now.IsGpuAsleep ? "Asleep" : metric == Metric.Cpu && _recent.Count < 2 ? "\u2026" : "N/A";

    public static double HueOf(Metric metric) => metric switch { Metric.Cpu => Palette.Cyan, Metric.Gpu => Palette.Violet, _ => Palette.Teal };

    public static string NameOf(Metric metric) => metric switch { Metric.Cpu => "CPU", Metric.Gpu => "GPU", _ => "Memory" };

    public bool IsHigh(Metric metric) => IsLive && _recent.Count >= EnoughToJudge && Average(metric, BusyTime) >= Busy;

    private Brush InkOf(Metric metric) => IsHigh(metric) ? Palette.Act : Palette.Bright;

    private double? Average(Metric metric, TimeSpan over)
    {
        if (_recent.Count == 0) return null;
        var since = _recent[^1].TakenAt - over;
        return _recent.Where(r => r.TakenAt > since).Average(r => Of(r, metric));
    }

    public void Take(Vitals reading)
    {
        _recent.Add(reading);
        _recent.RemoveAll(r => r.TakenAt < reading.TakenAt - RecentTime);
        LastSeen = reading.TakenAt;
        Become(PcState.Live);
    }

    public void Become(PcState state, string problem = "")
    {
        (State, Problem) = (state, problem);
        Tell();
    }

    private void Change<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Tell();
    }

    private void Tell() => PropertyChanged?.Invoke(this, new(null));
}
