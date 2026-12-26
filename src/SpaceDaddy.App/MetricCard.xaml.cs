using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>One graphics card out of several.</summary>
public sealed record CardLine(string Name, string Value);

/// <summary>CPU, GPU or memory in the details of a PC: the number now, and how it has been.</summary>
public partial class MetricCard : UserControl
{
    private Metric _metric;

    public MetricCard() => InitializeComponent();

    public Metric Metric
    {
        get => _metric;
        set
        {
            _metric = Chart.Metric = value;
            NameText.Text = PcVitals.NameOf(value);
            Dot.Fill = Palette.Solid(PcVitals.HueOf(value), 0.9, 0.6, 1);
        }
    }

    public void ShowNow(PcVitals pc)
    {
        ValueText.Text = pc.TextOf(Metric);
        ValueText.Foreground = pc.IsHigh(Metric) ? Palette.Act : Palette.Bright;
        ValueText.Opacity = pc.Fade;
        NoteText.Text = Metric switch { Metric.Memory => pc.MemoryNote, Metric.Gpu => pc.GpuNote, _ => "" };
        // With one card the number above already says it.
        var lines = Metric == Metric.Gpu && pc.Now is { Gpus: { Count: > 1 } gpus } ? gpus.Select(g => new CardLine(g.Name, TextOf(g))).ToList() : [];
        if (Cards.ItemsSource is not List<CardLine> shown || !shown.SequenceEqual(lines)) Cards.ItemsSource = lines;
    }

    private static string RangeOf(double low, double high, double average) => Math.Round(low) == Math.Round(high) ? $"{low:0}% throughout" : $"{low:0}% to {high:0}%, {average:0}% on average";

    private static string TextOf(GpuVitals gpu) => gpu.IsAsleep ? "Asleep" : gpu.Percent is { } percent ? $"{percent:0}%" : "N/A";

    public void ShowPast(IReadOnlyList<Mark> marks, DateTimeOffset from, DateTimeOffset to, TimeSpan apart)
    {
        Chart.Show(marks, from, to, apart);
        var known = marks.Where(m => m.Value is not null).ToList();
        RangeText.Text = known.Count == 0 ? "No readings for this time" : RangeOf(known.Min(m => m.Value!.Value), known.Max(m => m.Peak ?? m.Value!.Value), known.Average(m => m.Value!.Value));
        AutomationProperties.SetName(Chart, VitalsChart.Describe(Metric, marks));
    }
}
