using System.Windows;
using System.Windows.Media;

namespace DiscoDaddy.App;

/// <summary>The night sky behind the whole window. It only moves when you do.</summary>
public sealed class StarField : FrameworkElement
{
    private const double Overscan = 0.15;
    private static readonly double[] Depths = [0.35, 1];

    private readonly DrawingVisual[] _layers;
    private readonly ScaleTransform[] _zooms;
    private readonly TranslateTransform[] _shifts;

    public StarField()
    {
        _zooms = [.. Depths.Select(_ => new ScaleTransform(1, 1))];
        _shifts = [.. Depths.Select(_ => new TranslateTransform())];
        _layers = [.. Depths.Select((_, i) => new DrawingVisual { Transform = new TransformGroup { Children = { _zooms[i], _shifts[i] } }, CacheMode = new BitmapCache() })];
        foreach (var layer in _layers) AddVisualChild(layer);
        // Last, because WPF looks at the layers as soon as this changes.
        IsHitTestVisible = false;
    }

    protected override int VisualChildrenCount => _layers.Length;

    protected override Visual GetVisualChild(int index) => _layers[index];

    /// <param name="x">Where the pointer is across the window, from -1 to 1.</param>
    /// <param name="y">Where the pointer is down the window, from -1 to 1.</param>
    public void Lean(double x, double y)
    {
        for (var i = 0; i < Depths.Length; i++)
        {
            _shifts[i].X = -14 * Depths[i] * x;
            _shifts[i].Y = -10 * Depths[i] * y;
        }
    }

    /// <param name="amount">Positive while flying in, negative while flying out, 0 at rest.</param>
    public void Rush(double amount)
    {
        for (var i = 0; i < Depths.Length; i++) _zooms[i].ScaleX = _zooms[i].ScaleY = 1 + 0.35 * Depths[i] * Math.Max(-0.3, amount);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        var random = new Random(7);
        var (w, h) = (ActualWidth, ActualHeight);
        for (var i = 0; i < _layers.Length; i++)
        {
            (_zooms[i].CenterX, _zooms[i].CenterY) = (w / 2, h / 2);
            using var draw = _layers[i].RenderOpen();
            var count = (int)(w * h / (i == 0 ? 5200 : 16000));
            for (var n = 0; n < count; n++)
            {
                var size = (0.35 + 0.75 * Math.Pow(random.NextDouble(), 3)) * (0.7 + Depths[i]);
                var at = new Point((random.NextDouble() * (1 + 2 * Overscan) - Overscan) * w, (random.NextDouble() * (1 + 2 * Overscan) - Overscan) * h);
                draw.DrawEllipse(Palette.Solid(random.Next(200, 280), 0.5, 0.88, 0.25 + 0.5 * random.NextDouble()), null, at, size, size);
            }
        }
    }

    protected override void OnRender(DrawingContext draw)
    {
        var all = new Rect(RenderSize);
        draw.DrawRectangle(Palette.Solid(232, 0.45, 0.045, 1), null, all);
        draw.DrawRectangle(Cloud(265, 0.30, new(0.80, 0.18)), null, all);
        draw.DrawRectangle(Cloud(195, 0.20, new(0.35, 0.95)), null, all);
        draw.DrawRectangle(Cloud(330, 0.12, new(0.98, 0.85)), null, all);
    }

    private static Brush Cloud(double hue, double strength, Point centre)
    {
        var brush = new RadialGradientBrush { Center = centre, GradientOrigin = centre, RadiusX = 0.55, RadiusY = 0.7 };
        brush.GradientStops.Add(new(Palette.Hsl(hue, 0.7, 0.4, strength), 0));
        brush.GradientStops.Add(new(Palette.Hsl(hue, 0.7, 0.3, strength * 0.35), 0.5));
        brush.GradientStops.Add(new(Palette.Hsl(hue, 0.7, 0.2, 0), 1));
        brush.Freeze();
        return brush;
    }
}
