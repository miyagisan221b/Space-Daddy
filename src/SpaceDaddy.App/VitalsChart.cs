using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>One point on a chart. Null when nothing was read, which shows as a gap and never as zero.</summary>
/// <param name="Peak">The highest in that stretch of time. Null when it's a single reading.</param>
public readonly record struct Mark(DateTimeOffset At, double? Value, double? Peak = null);

/// <summary>A percentage over time, always from 0 to 100 so charts can be compared. The small kind is just the line.</summary>
public sealed class VitalsChart : FrameworkElement
{
    private const double Small = 12;
    private static readonly Brush Ink = Palette.Solid(230, 0.3, 0.74, 1);
    private static readonly Brush Bright = Palette.Solid(230, 1, 0.98, 1);
    private static readonly Brush Tip = Palette.Solid(220, 0.3, 0.2, 1);
    private static readonly Pen Grid = Solid(Palette.Solid(230, 0.4, 0.8, 0.14), 1);
    private static readonly Pen Cross = Solid(Palette.Solid(230, 0.4, 0.8, 0.5), 1);
    private static readonly Typeface Face = new("Segoe UI");

    private IReadOnlyList<Mark> _marks = [];
    private DateTimeOffset _from;
    private DateTimeOffset _to;
    private TimeSpan _apart;
    private int? _over;

    /// <summary>A PC whose last ten minutes this follows by itself.</summary>
    public static readonly DependencyProperty PcProperty = DependencyProperty.Register(nameof(Pc), typeof(PcVitals), typeof(VitalsChart), new(null, (chart, change) => ((VitalsChart)chart).Follow((PcVitals?)change.OldValue, (PcVitals?)change.NewValue)));

    public PcVitals? Pc { get => (PcVitals?)GetValue(PcProperty); set => SetValue(PcProperty, value); }

    public Metric Metric
    {
        get;
        set
        {
            field = value;
            // In a list, the PC can be known before this is.
            if (Pc is { } pc) ShowRecent(pc);
        }
    }

    internal IReadOnlyList<Mark> Marks => _marks;

    public bool IsSmall { get; set; }

    private double Left => IsSmall ? 0 : 40;
    private double Right => IsSmall ? 3 : 6;
    private double Top => IsSmall ? 3 : 8;
    private double Bottom => IsSmall ? 2 : 20;

    /// <param name="marks">Oldest first.</param>
    /// <param name="apart">How far apart they usually are. Any further is a gap.</param>
    public void Show(IReadOnlyList<Mark> marks, DateTimeOffset from, DateTimeOffset to, TimeSpan apart)
    {
        (_marks, _from, _to, _apart) = (marks, from, to, apart);
        if (_over >= marks.Count) _over = null;
        InvalidateVisual();
    }

    // Held loosely, or a PC would keep every row that was ever drawn for it.
    private void Follow(PcVitals? old, PcVitals? now)
    {
        if (old is not null) PropertyChangedEventManager.RemoveHandler(old, OnPcChanged, "");
        if (now is null) return;
        PropertyChangedEventManager.AddHandler(now, OnPcChanged, "");
        ShowRecent(now);
    }

    private void OnPcChanged(object? sender, PropertyChangedEventArgs e) => ShowRecent((PcVitals)sender!);

    public void ShowRecent(PcVitals pc)
    {
        var to = pc.Recent.Count > 0 ? pc.Recent[^1].TakenAt : DateTimeOffset.Now;
        Show([.. pc.Recent.Select(r => new Mark(r.TakenAt, PcVitals.Of(r, Metric)))], to - PcVitals.RecentTime, to, TimeSpan.FromSeconds(2));
    }

    /// <summary>The runs of points with nothing missing between them.</summary>
    internal static IEnumerable<IReadOnlyList<Mark>> Runs(IReadOnlyList<Mark> marks, TimeSpan apart)
    {
        var run = new List<Mark>();
        foreach (var mark in marks)
        {
            if (run.Count > 0 && (mark.Value is null || mark.At - run[^1].At > 3 * apart))
            {
                yield return run;
                run = [];
            }
            if (mark.Value is not null) run.Add(mark);
        }
        if (run.Count > 0) yield return run;
    }

    /// <summary>The whole chart in one sentence, for screen readers.</summary>
    public static string Describe(Metric metric, IReadOnlyList<Mark> marks)
    {
        var known = marks.Where(m => m.Value is not null).ToList();
        return known.Count == 0 ? $"No {PcVitals.NameOf(metric)} readings." : $"{PcVitals.NameOf(metric)} between {known.Min(m => m.Value):0}% and {known.Max(m => m.Peak ?? m.Value):0}%, {known.Average(m => m.Value):0}% on average.";
    }

    private double Across(DateTimeOffset at) => Left + (ActualWidth - Left - Right) * Math.Clamp((at - _from) / (_to - _from), 0, 1);

    private double Up(double percent) => ActualHeight - Bottom - (ActualHeight - Top - Bottom) * percent / 100;

    protected override void OnRender(DrawingContext draw)
    {
        // Without this the mouse is only noticed right on the line.
        draw.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        if (ActualWidth < Left + Right + 20 || ActualHeight < Top + Bottom + 5) return;
        var hue = PcVitals.HueOf(Metric);
        if (IsSmall) draw.DrawLine(Grid, new(0, Math.Round(Up(0)) + 0.5), new(ActualWidth, Math.Round(Up(0)) + 0.5));
        else DrawScale(draw);
        if (_to <= _from) return;

        var line = Solid(Palette.Solid(hue, 0.95, 0.65, 1), IsSmall ? 1.6 : 1.8);
        foreach (var run in Runs(_marks, _apart))
        {
            var points = Thin([.. run.Select(m => new Point(Across(m.At), Up(m.Value!.Value)))]);
            if (run.Any(m => m.Peak is not null)) draw.DrawGeometry(null, Solid(Palette.Solid(hue, 0.8, 0.65, 0.35), 1), Shape(Thin([.. run.Select(m => new Point(Across(m.At), Up(m.Peak ?? m.Value!.Value)))]), false));
            draw.DrawGeometry(Palette.Solid(hue, 0.95, 0.6, 0.15), null, Shape([new(points[0].X, Up(0)), .. points, new(points[^1].X, Up(0))], true));
            if (points.Count > 1) draw.DrawGeometry(null, line, Shape(points, false));
            else draw.DrawEllipse(line.Brush, null, points[0], 1.5, 1.5);
        }
        if (_marks.Count > 0 && _marks[^1] is { Value: { } last } end && _to - end.At <= 3 * _apart) draw.DrawEllipse(line.Brush, null, new(Across(end.At), Up(last)), 3, 3);
        if (!IsSmall && _over is { } over && _marks[over].Value is { } value) DrawTip(draw, _marks[over], new(Across(_marks[over].At), Up(value)), line.Brush);
    }

    private void DrawScale(DrawingContext draw)
    {
        foreach (var part in new[] { 0, 50, 100 })
        {
            var y = Math.Round(Up(part)) + 0.5;
            draw.DrawLine(Grid, new(Left, y), new(ActualWidth - Right, y));
            var label = Text($"{part}%", Ink);
            draw.DrawText(label, new(Left - 6 - label.Width, y - label.Height / 2));
        }
        var length = _to - _from;
        if (length <= TimeSpan.Zero) return;
        string[] labels = length <= PcVitals.RecentTime ? ["10 min ago", "5 min ago", "Now"] : [When(_from), When(_from + length / 2), "Now"];
        for (var i = 0; i < 3; i++)
        {
            var label = Text(labels[i], Ink);
            draw.DrawText(label, new(Left + (ActualWidth - Left - Right - label.Width) * i / 2, ActualHeight - label.Height));
        }

        string When(DateTimeOffset at) => length <= TimeSpan.FromDays(2) ? Words.Time(at) : at.LocalDateTime.ToString(length <= TimeSpan.FromDays(100) ? "d MMM" : "MMM yyyy", CultureInfo.CurrentCulture);
    }

    private void DrawTip(DrawingContext draw, Mark mark, Point at, Brush brush)
    {
        draw.DrawLine(Cross, new(at.X, Top), new(at.X, Up(0)));
        draw.DrawEllipse(brush, new Pen(Tip, 2), at, 5, 5);
        var value = Text(mark.Peak is { } peak && Math.Round(peak) > Math.Round(mark.Value!.Value) ? $"{mark.Value:0}%, up to {peak:0}%" : $"{mark.Value:0}%", Bright, 14);
        var when = Text(_to - _from <= PcVitals.RecentTime ? mark.At.LocalDateTime.ToString("h:mm:ss tt").ToLowerInvariant() : Words.When(mark.At), Ink);
        var (width, height) = (Math.Max(value.Width, when.Width) + 20, value.Height + when.Height + 10);
        // On whichever side has room, so it never covers the point.
        var left = Math.Max(0, at.X + 12 + width > ActualWidth ? at.X - 12 - width : at.X + 12);
        var top = Math.Clamp(at.Y - height / 2, 0, Math.Max(0, ActualHeight - height));
        draw.DrawRoundedRectangle(Tip, Grid, new(left, top, width, height), 8, 8);
        draw.DrawText(value, new(left + 10, top + 5));
        draw.DrawText(when, new(left + 10, top + 5 + value.Height));
    }

    // A year has far more hours than the chart has dots across. The highest in each is what people look for.
    private static IReadOnlyList<Point> Thin(IReadOnlyList<Point> points) =>
        points.Count < 2 || points.Count <= points[^1].X - points[0].X ? points : [.. points.GroupBy(p => Math.Floor(p.X)).Select(g => g.MinBy(p => p.Y))];

    private static FormattedText Text(string text, Brush brush, double size = Small) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, brush, 1.25);

    private static StreamGeometry Shape(IReadOnlyList<Point> points, bool isFilled)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(points[0], isFilled, isFilled);
            path.PolyLineTo([.. points.Skip(1)], !isFilled, true);
        }
        shape.Freeze();
        return shape;
    }

    private static Pen Solid(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsSmall) return;
        var x = e.GetPosition(this).X;
        Hover(Enumerable.Range(0, _marks.Count).Where(i => _marks[i].Value is not null).Select(i => (int?)i).MinBy(i => Math.Abs(Across(_marks[i!.Value].At) - x)));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(null);
    }

    internal void Hover(int? mark)
    {
        if (_over == mark) return;
        _over = mark;
        InvalidateVisual();
    }
}
