using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DiscoDaddy.Core;

namespace DiscoDaddy.App;

/// <summary>A folder drawn as blocks, with folders nested inside folders. The list beside it does the same job for keyboards and screen readers.</summary>
public sealed class BlockMap : FrameworkElement
{
    private const double Gap = 2;
    private const double Inset = 4;
    private const double Header = 24;
    private const double SmallestArea = 500;
    private static readonly Size SmallestToOpen = new(110, 74);
    private static readonly double[] LeafShades = [0.10, 0.20, 0.28];
    private const double FrameShade = 0.45;
    private static readonly FontFamily Face = new("Segoe UI Variable Text, Segoe UI");
    private static readonly Pen HoverPen = new(Brushes.White, 1.5);
    private static readonly Pen PickedPen = new(Brushes.White, 3.5);

    private sealed record Block(Rect Area, Spot Spot, Brush Colour, int Level, bool IsOpen);

    private readonly List<Block> _blocks = [];
    private FolderNode? _folder;
    private int _levels = 2;
    private Block? _hover;
    private string? _picked;

    public event Action<Spot>? Picked;
    public event Action<Spot>? Opened;
    public event Action<Spot?>? Hovered;
    public event Action? WentUp;

    public int BlockCount => _blocks.Count;

    public void Show(FolderNode? folder, int levels)
    {
        _folder = folder;
        _levels = levels;
        Arrange();
    }

    /// <summary>Outlines the block for this path, or the smallest drawn folder that contains it.</summary>
    public void Pick(string? path)
    {
        _picked = path;
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Arrange();
    }

    private void Arrange()
    {
        _blocks.Clear();
        _hover = null;
        if (_folder is not null) Place(Spot.Inside(_folder), new Rect(RenderSize), 1, null);
        InvalidateVisual();
    }

    private void Place(List<Spot> spots, Rect space, int level, Brush? parent)
    {
        double total = spots.Sum(s => s.Bytes);
        if (total <= 0 || space.Width <= 0 || space.Height <= 0) return;

        var perByte = space.Width * space.Height / total;
        var shown = spots.Where(s => s.Path is not null && s.Bytes * perByte >= SmallestArea).ToList();
        var rest = spots.Sum(s => s.Bytes) - shown.Sum(s => s.Bytes);
        if (rest > 0) shown.Add(new Spot("Smaller things", rest, 100 * rest / total, Palette.Rest));

        var index = 0;
        foreach (var (area, spot) in Squarify([.. shown.OrderByDescending(s => s.Bytes)], space))
        {
            var isOpen = level < _levels && spot.Folder is { } f && (f.Children.Length > 0 || f.BigFiles.Length > 0) && area.Width >= SmallestToOpen.Width && area.Height >= SmallestToOpen.Height;
            var own = parent is null || spot.Path is null ? spot.Colour : Palette.Darker(parent, LeafShades[index++ % LeafShades.Length]);
            _blocks.Add(new(area, spot, isOpen ? Palette.Darker(own, FrameShade) : own, level, isOpen));
            if (isOpen && spot.Folder is not null)
                Place(Spot.Inside(spot.Folder), new Rect(area.X + Inset, area.Y + Header + Inset, area.Width - 2 * Inset, area.Height - Header - 2 * Inset), level + 1, own);
        }
    }

    protected override void OnRender(DrawingContext draw)
    {
        draw.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        foreach (var block in _blocks)
        {
            var area = Shrink(block.Area);
            if (area.IsEmpty) continue;
            draw.DrawRoundedRectangle(block.Colour, null, area, 5, 5);
            Label(draw, block, area);
        }

        if (_hover is not null && Shrink(_hover.Area) is { IsEmpty: false } hover) draw.DrawRoundedRectangle(null, HoverPen, hover, 5, 5);
        var picked = _picked is null ? null : _blocks.LastOrDefault(b => b.Spot.Path is { } path && Spot.IsAtOrInside(_picked, path));
        if (picked is not null && Shrink(picked.Area) is { IsEmpty: false } chosen) draw.DrawRoundedRectangle(null, PickedPen, chosen, 5, 5);
    }

    private static Rect Shrink(Rect area)
    {
        area.Inflate(-Gap / 2, -Gap / 2);
        return area.IsEmpty || area.Width < 2 || area.Height < 2 ? Rect.Empty : area;
    }

    private void Label(DrawingContext draw, Block block, Rect area)
    {
        var left = block.IsOpen ? 8 : 9;
        var width = area.Width - 2 * left;
        if (width < 34 || area.Height < 20) return;

        if (block.IsOpen)
        {
            var size = Text(block.Spot.SizeText, 13, FontWeights.Normal, width);
            var room = width - size.Width - 10;
            if (room < 30) return;
            draw.DrawText(Text(block.Spot.Name, 13, FontWeights.SemiBold, room), new Point(area.X + left, area.Y + 4));
            draw.DrawText(size, new Point(area.Right - left - size.Width, area.Y + 4));
            return;
        }

        var name = Text(block.Spot.Name, block.Level == 1 ? 15 : 13, FontWeights.SemiBold, width);
        var top = Math.Min(8, (area.Height - name.Height) / 2);
        draw.DrawText(name, new Point(area.X + left, area.Y + top));
        if (area.Height > 2 * name.Height + 14) draw.DrawText(Text(block.Spot.SizeText, 13, FontWeights.Normal, width), new Point(area.X + left, area.Y + top + name.Height + 1));
    }

    private FormattedText Text(string text, double size, FontWeight weight, double width) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(Face, FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip)
    {
        MaxTextWidth = width,
        MaxLineCount = 1,
        Trimming = TextTrimming.CharacterEllipsis,
    };

    protected override void OnMouseMove(MouseEventArgs e) => Hover(At(e.GetPosition(this)));

    protected override void OnMouseLeave(MouseEventArgs e) => Hover(null);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Press(e.GetPosition(this), e.ClickCount);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) => Press(e.GetPosition(this), 1);

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Scroll(e.GetPosition(this), e.Delta);
        e.Handled = true;
    }

    public void Press(Point point, int clicks)
    {
        if (At(point) is not { Spot.Path: not null } block) return;
        if (clicks == 2) Opened?.Invoke(block.Spot);
        else if (clicks == 1) Picked?.Invoke(block.Spot);
    }

    /// <summary>Away from you goes in one level, so it's easy to see where you went. Towards you comes back up.</summary>
    public void Scroll(Point point, int delta)
    {
        if (delta < 0) WentUp?.Invoke();
        else if (_blocks.FirstOrDefault(b => b.Level == 1 && b.Area.Contains(point)) is { Spot.Folder: not null } block) Opened?.Invoke(block.Spot);
    }

    private Block? At(Point point) => _blocks.LastOrDefault(b => b.Area.Contains(point));

    private void Hover(Block? block)
    {
        if (block == _hover) return;
        _hover = block;
        Hovered?.Invoke(block?.Spot);
        InvalidateVisual();
    }

    // Squarified treemap: fills the short side with a row at a time, keeping blocks close to square so labels fit.
    private static List<(Rect, Spot)> Squarify(List<Spot> spots, Rect space)
    {
        var placed = new List<(Rect, Spot)>();
        var scale = space.Width * space.Height / spots.Sum(s => s.Bytes);
        var next = 0;
        while (next < spots.Count)
        {
            var side = Math.Min(space.Width, space.Height);
            if (side <= 0) break;
            var count = 1;
            var area = spots[next].Bytes * scale;
            while (next + count < spots.Count)
            {
                var wider = area + spots[next + count].Bytes * scale;
                if (Worst(spots, next, count + 1, wider, side, scale) > Worst(spots, next, count, area, side, scale)) break;
                area = wider;
                count++;
            }

            var depth = area / side;
            var offset = 0d;
            var across = space.Width >= space.Height;
            foreach (var spot in spots.GetRange(next, count))
            {
                var length = spot.Bytes * scale / depth;
                placed.Add((across ? new Rect(space.X, space.Y + offset, depth, length) : new Rect(space.X + offset, space.Y, length, depth), spot));
                offset += length;
            }
            space = across
                ? new Rect(space.X + depth, space.Y, Math.Max(0, space.Width - depth), space.Height)
                : new Rect(space.X, space.Y + depth, space.Width, Math.Max(0, space.Height - depth));
            next += count;
        }
        return placed;
    }

    private static double Worst(List<Spot> spots, int start, int count, double area, double side, double scale)
    {
        var depth = area / side;
        var longest = spots[start].Bytes * scale / depth;
        var shortest = spots[start + count - 1].Bytes * scale / depth;
        return Math.Max(longest / depth, depth / shortest);
    }
}
