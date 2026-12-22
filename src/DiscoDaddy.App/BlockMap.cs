using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DiscoDaddy.App;

/// <summary>One folder as a few labelled blocks. Bigger block, bigger folder. The list beside it does the same job for keyboards and screen readers.</summary>
public sealed class BlockMap : FrameworkElement
{
    private const double Gap = 4;
    private const double Padding = 10;
    private static readonly Typeface Face = new("Segoe UI Variable Text, Segoe UI");
    private static readonly Pen HoverPen = new(Brushes.White, 3);

    private IReadOnlyList<Thing> _things = [];
    private List<(Rect Area, Thing Thing)> _blocks = [];
    private Thing? _hover;

    public event Action<Thing>? Picked;

    public void Show(IReadOnlyList<Thing> things)
    {
        _things = things;
        _hover = null;
        Arrange();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Arrange();
    }

    private void Arrange()
    {
        _blocks = Squarify([.. _things.Where(t => t.Bytes > 0)], new Rect(RenderSize));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        foreach (var (area, thing) in _blocks)
        {
            var block = area;
            block.Inflate(-Gap / 2, -Gap / 2);
            if (block.IsEmpty || block.Width < 2 || block.Height < 2) continue;

            draw.DrawRoundedRectangle(thing.Colour, thing == _hover && thing.CanOpen ? HoverPen : null, block, 6, 6);
            var room = (Width: block.Width - 2 * Padding, Height: block.Height - 2 * Padding);
            if (room.Width < 50 || room.Height < 18) continue;

            var name = Text(thing.Name, 15, FontWeights.SemiBold, room.Width);
            draw.DrawText(name, block.TopLeft + new Vector(Padding, Padding));
            if (room.Height > 42) draw.DrawText(Text(thing.SizeText, 14, FontWeights.Normal, room.Width), block.TopLeft + new Vector(Padding, Padding + name.Height + 2));
        }
    }

    private FormattedText Text(string text, double size, FontWeight weight, double width) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(Face.FontFamily, FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip)
    {
        MaxTextWidth = width,
        MaxLineCount = 1,
        Trimming = TextTrimming.CharacterEllipsis,
    };

    protected override void OnMouseMove(MouseEventArgs e) => Hover(At(e.GetPosition(this)));

    protected override void OnMouseLeave(MouseEventArgs e) => Hover(null);

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (At(e.GetPosition(this)) is { CanOpen: true } thing) Picked?.Invoke(thing);
    }

    private Thing? At(Point point) => _blocks.FirstOrDefault(b => b.Area.Contains(point)).Thing;

    private void Hover(Thing? thing)
    {
        if (thing == _hover) return;
        _hover = thing;
        Cursor = thing?.CanOpen == true ? Cursors.Hand : null;
        ToolTip = thing is null ? null : $"{thing.Name}, {thing.SizeText}";
        InvalidateVisual();
    }

    // Squarified treemap: fills the short side with a row at a time, keeping blocks close to square so labels fit.
    private static List<(Rect, Thing)> Squarify(List<Thing> things, Rect space)
    {
        var placed = new List<(Rect, Thing)>();
        double total = things.Sum(t => t.Bytes);
        if (total <= 0 || space.Width <= 0 || space.Height <= 0) return placed;

        var scale = space.Width * space.Height / total;
        var next = 0;
        while (next < things.Count)
        {
            var side = Math.Min(space.Width, space.Height);
            var count = 1;
            var area = things[next].Bytes * scale;
            while (next + count < things.Count)
            {
                var wider = area + things[next + count].Bytes * scale;
                if (Worst(things, next, count + 1, wider, side, scale) > Worst(things, next, count, area, side, scale)) break;
                area = wider;
                count++;
            }

            var depth = area / side;
            var offset = 0d;
            foreach (var thing in things.GetRange(next, count))
            {
                var length = thing.Bytes * scale / depth;
                placed.Add((space.Width >= space.Height
                    ? new Rect(space.X, space.Y + offset, depth, length)
                    : new Rect(space.X + offset, space.Y, length, depth), thing));
                offset += length;
            }
            space = space.Width >= space.Height
                ? new Rect(space.X + depth, space.Y, Math.Max(0, space.Width - depth), space.Height)
                : new Rect(space.X, space.Y + depth, space.Width, Math.Max(0, space.Height - depth));
            next += count;
        }
        return placed;
    }

    private static double Worst(List<Thing> things, int start, int count, double area, double side, double scale)
    {
        var depth = area / side;
        var longest = things[start].Bytes * scale / depth;
        var shortest = things[start + count - 1].Bytes * scale / depth;
        return Math.Max(longest / depth, depth / shortest);
    }
}
