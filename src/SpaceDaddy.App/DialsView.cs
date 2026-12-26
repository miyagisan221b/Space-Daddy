using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SpaceDaddy.App;

/// <summary>
/// Every PC as a dial. Three arcs run from 0 at the left, round the bottom, to 100 at the right: CPU outside, then GPU, then memory.
/// They're all the same size and stay where they are, so only the arcs move. The list beside it does the same job for keyboards and screen readers.
/// </summary>
public sealed class DialsView : FrameworkElement
{
    private const double Biggest = 215;
    // Any smaller and the badges would cover the arcs.
    private const double SmallestWithArcs = 112;
    private const double Gap = 16;
    private const double PlateRoom = 28;
    private const double Start = 192;
    private const double Sweep = 204;
    private static readonly (Metric Metric, double Reach)[] Arcs = [(Metric.Cpu, 0.8), (Metric.Gpu, 0.64), (Metric.Memory, 0.48)];

    private readonly Lettering _lettering;
    private IReadOnlyList<PcVitals> _pcs = [];
    private List<(PcVitals Pc, Point At, double R)> _dials = [];
    private Thickness _covered;
    private string? _hover;
    private string? _picked;

    public DialsView() => _lettering = new(this);

    public event Action<PcVitals>? Picked;
    public event Action<PcVitals>? Opened;

    public Thickness Covered
    {
        get => _covered;
        set
        {
            _covered = value;
            Arrange();
        }
    }

    public void Show(IReadOnlyList<PcVitals> pcs)
    {
        _pcs = pcs;
        Arrange();
    }

    public void Pick(PcVitals? pc)
    {
        _picked = pc?.Pc;
        InvalidateVisual();
    }

    private void Arrange()
    {
        _dials = [.. Place(_pcs.Count, new(Math.Max(0, ActualWidth - _covered.Left - _covered.Right), Math.Max(0, ActualHeight - _covered.Top - _covered.Bottom))).Select((d, i) => (_pcs[i], new Point(_covered.Left + d.At.X, _covered.Top + d.At.Y), d.R))];
        InvalidateVisual();
    }

    /// <summary>Rows of equal dials, as big as they can be.</summary>
    internal static IReadOnlyList<(Point At, double R)> Place(int count, Size room)
    {
        if (count == 0) return [];
        var (columns, r) = Enumerable.Range(1, count).Select(c => (Columns: c, R: Math.Min((room.Width / c - Gap) / 2, (room.Height / Rows(c) - Gap - PlateRoom) / 2))).MaxBy(d => d.R);
        if (r < 10) return [];
        r = Math.Min(r, Biggest);
        // Kept together in the middle instead of spread to the edges.
        var (wide, high) = (Math.Min(room.Width / columns, 2 * r + 3 * Gap), Math.Min(room.Height / Rows(columns), 2 * r + 3 * Gap + PlateRoom));
        return [.. Enumerable.Range(0, count).Select(i =>
        {
            var row = i / columns;
            var inRow = Math.Min(columns, count - row * columns);
            return (new Point(room.Width / 2 + (i % columns - (inRow - 1) / 2.0) * wide, room.Height / 2 + (row - (Rows(columns) - 1) / 2.0) * high + PlateRoom / 2), r);
        })];

        int Rows(int c) => (count + c - 1) / c;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Arrange();
    }

    /// <summary>The PC at this point, by its dial, plate or badges.</summary>
    public PcVitals? At(Point point) => _dials.Where(d => (point - d.At).Length <= d.R || Math.Abs(point.X - d.At.X) < 80 && point.Y > d.At.Y - d.R - PlateRoom && point.Y < d.At.Y).Select(d => d.Pc).FirstOrDefault();

    public void Press(Point point, int clicks)
    {
        if (At(point) is not { } pc) return;
        if (clicks == 1) Picked?.Invoke(pc);
        else if (clicks == 2) Opened?.Invoke(pc);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Press(e.GetPosition(this), e.ClickCount);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) => Hover(At(e.GetPosition(this))?.Pc);

    protected override void OnMouseLeave(MouseEventArgs e) => Hover(null);

    private void Hover(string? pc)
    {
        if (pc == _hover) return;
        _hover = pc;
        Cursor = pc is null ? null : Cursors.Hand;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Transparent, null, new(RenderSize));
        foreach (var (pc, at, r) in _dials)
        {
            CosmosView.DrawDial(draw, at, r, pc.Pc == Pc.This, !pc.HasReading, pc.Pc == _hover);
            if (pc.Pc == _picked) draw.DrawEllipse(null, new Pen(Palette.Solid(Palette.Gold, 0.85, 0.68, 1), 2), at, r + 5, r + 5);
            draw.PushOpacity(pc.Fade);
            if (pc.HasReading && r >= SmallestWithArcs) DrawArcs(draw, pc, at, r);
            var under = DrawPlate(draw, pc, at, r);
            if (pc.HasReading) DrawBadges(draw, pc, at, r, under);
            else DrawWhy(draw, pc, at, r);
            draw.Pop();
        }
    }

    private static void DrawArcs(DrawingContext draw, PcVitals pc, Point at, double r)
    {
        var thick = 0.07 * r;
        foreach (var (metric, reach) in Arcs)
        {
            var isAsleep = metric == Metric.Gpu && pc.Now!.IsGpuAsleep;
            var value = pc.Of(metric);
            var hue = PcVitals.HueOf(metric);
            // Asleep is dotted and unknown is broken up. A plain empty track would look like zero.
            if (isAsleep) draw.DrawGeometry(null, new Pen(Palette.Solid(hue, 0.5, 0.5, 0.6), 0.4 * thick) { DashStyle = new([0, 2.6], 0), DashCap = PenLineCap.Round }, Arc(at, reach * r, 1));
            else if (value is null) draw.DrawGeometry(null, new Pen(Palette.Solid(230, 0.3, 0.7, 0.2), 0.3 * thick) { DashStyle = new([4, 4], 0) }, Arc(at, reach * r, 1));
            else
            {
                draw.DrawGeometry(null, Round(Palette.Solid(230, 0.3, 0.7, 0.1), thick), Arc(at, reach * r, 1));
                var share = Math.Clamp(value.Value / 100, 0.004, 1);
                var brush = pc.IsHigh(metric) ? Palette.Act : Palette.Solid(hue, 0.9, 0.6, 1);
                draw.DrawGeometry(null, Round(brush, thick), Arc(at, reach * r, share));
                draw.DrawEllipse(Palette.Bright, null, On(at, reach * r, share), 0.25 * thick, 0.25 * thick);
            }
        }

        static Pen Round(Brush brush, double thickness) => new(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
    }

    private static Point On(Point at, double reach, double share)
    {
        var angle = (Start - Sweep * share) * Math.PI / 180;
        return new(at.X + reach * Math.Cos(angle), at.Y + reach * Math.Sin(angle));
    }

    private static Geometry Arc(Point at, double reach, double share)
    {
        var arc = new StreamGeometry();
        using (var path = arc.Open())
        {
            path.BeginFigure(On(at, reach, 0), false, false);
            path.ArcTo(On(at, reach, share), new(reach, reach), 0, Sweep * share > 180, SweepDirection.Counterclockwise, true, false);
        }
        arc.Freeze();
        return arc;
    }

    /// <returns>Where the plate ends.</returns>
    private double DrawPlate(DrawingContext draw, PcVitals pc, Point at, double r)
    {
        var (name, note) = (_lettering.Of(pc.Name, 18, true), _lettering.Of($"{pc.DrivesText}, {char.ToLowerInvariant(pc.StateText[0])}{pc.StateText[1..]}", 13, false));
        var (w, h) = (Math.Max(name.Width, note.Width) + 28, name.Height + note.Height + 10);
        var place = new Rect(at.X - w / 2, at.Y - r - h / 2, w, h);
        var edge = pc.Pc == _picked ? Palette.Solid(Palette.Gold, 0.85, 0.68, 1) : Palette.Solid(214, 0.4, pc.Pc == Pc.This ? 0.93 : 0.68, pc.Pc == _hover ? 1 : 0.6);
        draw.DrawRoundedRectangle(Palette.Solid(222, 0.32, pc.Pc == _hover ? 0.22 : 0.14, 0.95), new Pen(edge, 1.2), place, 12, 12);
        Lettering.Write(draw, name, at.X - name.Width / 2, place.Y + 4);
        Lettering.Write(draw, note, at.X - note.Width / 2, place.Y + 4 + name.Height);
        return place.Bottom;
    }

    private void DrawBadges(DrawingContext draw, PcVitals pc, Point at, double r, double under)
    {
        var badges = Arcs.Select(a => (a.Metric, Label: _lettering.Of(PcVitals.NameOf(a.Metric), 12, false), Value: _lettering.Of(pc.TextOf(a.Metric), 15, true))).ToList();
        // The same width whatever the numbers are, so nothing shifts as they change.
        var widths = badges.Select(b => Math.Max(b.Label.Width + 14, _lettering.Of(b.Metric == Metric.Gpu ? "Asleep" : "100%", 15, true).Width) + 16).ToList();
        // They'd run into the next dial. The buttons along the top still have the numbers.
        if (widths.Sum() > 2 * r + Gap) return;
        var height = badges[0].Label.Height + badges[0].Value.Height + 8;
        var x = at.X - widths.Sum() / 2;
        draw.DrawRoundedRectangle(Palette.Solid(222, 0.35, 0.1, 0.92), new Pen(Palette.Solid(214, 0.4, 0.68, 0.3), 1), new(x, under + 5, widths.Sum(), height), 9, 9);
        foreach (var ((metric, label, value), width) in badges.Zip(widths))
        {
            var left = x + (width - label.Width - 11) / 2;
            draw.DrawEllipse(pc.IsHigh(metric) ? Palette.Act : Palette.Solid(PcVitals.HueOf(metric), 0.9, 0.6, 1), null, new(left + 3.5, under + 9 + label.Height / 2), 3.5, 3.5);
            Lettering.Write(draw, label, left + 11, under + 8);
            Lettering.Write(draw, value, x + (width - value.Width) / 2, under + 8 + label.Height);
            x += width;
            if (metric != Metric.Memory) draw.DrawLine(new Pen(Palette.Solid(214, 0.4, 0.68, 0.2), 1), new(x, under + 11), new(x, under + height));
        }
    }

    private void DrawWhy(DrawingContext draw, PcVitals pc, Point at, double r)
    {
        var (title, note) = (_lettering.Of(pc.StateText, 18, true, 0.75), _lettering.Of(pc.State == PcState.Off ? "Pick it to turn it on" : pc.State == PcState.Trouble ? "Pick it to see why" : pc.SeenText, 13, false, 0.75));
        Lettering.Write(draw, title, at.X - title.Width / 2, at.Y - title.Height / 2);
        if (note.Width < 1.8 * r) Lettering.Write(draw, note, at.X - note.Width / 2, at.Y + title.Height / 2);
    }
}
