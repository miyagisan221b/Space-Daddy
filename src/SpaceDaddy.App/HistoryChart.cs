using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Free space on one drive over time. It starts at zero, so a line near the bottom means the drive really is nearly full.</summary>
public sealed class HistoryChart : FrameworkElement
{
    private const double Left = 64;
    private const double Right = 14;
    private const double Top = 14;
    private const double Bottom = 26;
    private const double Small = 12.5;
    private const long GB = 1024L * 1024 * 1024;
    private static readonly TimeSpan ShowsTimes = TimeSpan.FromDays(2);

    private static readonly Brush Ink = Palette.Solid(230, 0.3, 0.74, 1);
    private static readonly Brush Bright = Palette.Solid(230, 1, 0.98, 1);
    private static readonly Brush Fill = Palette.Solid(Palette.Cyan, 0.99, 0.6, 0.12);
    private static readonly Brush Tip = Palette.Solid(220, 0.3, 0.2, 1);
    private static readonly Pen Line = Solid(Palette.Solid(Palette.Cyan, 0.99, 0.6, 1), 2);
    private static readonly Pen Grid = Solid(Palette.Solid(230, 0.4, 0.8, 0.15), 1);
    private static readonly Pen Cross = Solid(Palette.Solid(230, 0.4, 0.8, 0.5), 1);
    private static readonly Typeface Face = new("Segoe UI");

    private IReadOnlyList<Reading> _readings = [];
    private int? _over;

    public IReadOnlyList<Reading> Readings
    {
        get => _readings;
        set
        {
            _readings = value;
            _over = null;
            InvalidateVisual();
        }
    }

    /// <summary>The next round number at or above this, so the lines across have readable labels.</summary>
    public static long Ceiling(long bytes)
    {
        // From 1000 GB up, sizes are written in TB, so round numbers have to be round there too.
        var unit = bytes >= 1000 * GB ? 1024d * GB : GB;
        var step = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, bytes / unit))));
        double[] steps = [step, 2 * step, 4 * step, 6 * step, 8 * step, 10 * step];
        return (long)(unit * steps.First(s => s * unit >= bytes));
    }

    /// <summary>The whole chart in one sentence.</summary>
    public static string Describe(IReadOnlyList<Reading> readings)
    {
        if (readings.Count < 2) return "This fills in as the nightly check runs.";
        var change = readings[^1].FreeBytes - readings[0].FreeBytes;
        var since = Words.When(readings[0].TakenAt);
        return Math.Abs(change) < GB ? $"About the same as {since}." : $"{Words.Size(Math.Abs(change))} {(change < 0 ? "less" : "more")} free space than {since}.";
    }

    /// <summary>Which reading is nearest to this spot across the chart.</summary>
    internal int? NearestTo(double x) => _readings.Count < 2 ? null : Enumerable.Range(0, _readings.Count).MinBy(i => Math.Abs(At(i).X - x));

    protected override Size MeasureOverride(Size room) => new(double.IsInfinity(room.Width) ? 600 : room.Width, 180);

    private double Highest => Ceiling(_readings.Max(r => r.FreeBytes));

    private Point At(int i)
    {
        var start = _readings[0].TakenAt;
        var span = Math.Max(1, (_readings[^1].TakenAt - start).TotalSeconds);
        return new(Left + (ActualWidth - Left - Right) * (_readings[i].TakenAt - start).TotalSeconds / span, Up(_readings[i].FreeBytes));
    }

    private double Up(double bytes) => ActualHeight - Bottom - (ActualHeight - Top - Bottom) * bytes / Highest;

    protected override void OnRender(DrawingContext draw)
    {
        // Without this the mouse is only noticed right on the line.
        draw.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        if (_readings.Count < 2 || ActualWidth < Left + Right + 50) return;

        foreach (var part in new[] { 0, 0.5, 1 })
        {
            var y = Math.Round(Up(part * Highest)) + 0.5;
            draw.DrawLine(Grid, new(Left, y), new(ActualWidth - Right, y));
            var label = Text(part == 0 ? "0" : Words.Size((long)(part * Highest)), Ink);
            draw.DrawText(label, new(Left - 10 - label.Width, y - label.Height / 2));
        }

        var points = Enumerable.Range(0, _readings.Count).Select(At).ToList();
        draw.DrawGeometry(Fill, null, Shape([new(points[0].X, Up(0)), .. points, new(points[^1].X, Up(0))], true));
        draw.DrawGeometry(null, Line, Shape(points, false));
        draw.DrawEllipse(Line.Brush, null, points[^1], 4, 4);

        var first = Text(Date(_readings[0]), Ink);
        draw.DrawText(first, new(Left, ActualHeight - first.Height));
        var last = Text(Date(_readings[^1]), Ink);
        draw.DrawText(last, new(ActualWidth - Right - last.Width, ActualHeight - last.Height));

        if (_over is { } over) DrawTip(draw, points[over], _readings[over]);
    }

    private void DrawTip(DrawingContext draw, Point at, Reading reading)
    {
        draw.DrawLine(Cross, new(at.X, Top), new(at.X, Up(0)));
        draw.DrawEllipse(Line.Brush, new Pen(Tip, 2), at, 6, 6);
        var size = Text($"{Words.Size(reading.FreeBytes)} free", Bright, 14);
        var when = Text(Words.When(reading.TakenAt), Ink);
        var width = Math.Max(size.Width, when.Width) + 24;
        var height = size.Height + when.Height + 14;
        // On whichever side has room, so it never covers the point.
        var left = at.X + 14 + width > ActualWidth ? at.X - 14 - width : at.X + 14;
        var top = Math.Clamp(at.Y - height / 2, 0, ActualHeight - height);
        draw.DrawRoundedRectangle(Tip, Grid, new(left, top, width, height), 8, 8);
        draw.DrawText(size, new(left + 12, top + 7));
        draw.DrawText(when, new(left + 12, top + 7 + size.Height));
    }

    private string Date(Reading reading) => reading.TakenAt.LocalDateTime.ToString(_readings[^1].TakenAt - _readings[0].TakenAt < ShowsTimes ? "d MMM, h:mm tt" : "d MMM", CultureInfo.CurrentCulture);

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
        Hover(NearestTo(e.GetPosition(this).X));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(null);
    }

    internal void Hover(int? reading)
    {
        if (_over == reading) return;
        _over = reading;
        InvalidateVisual();
    }
}
