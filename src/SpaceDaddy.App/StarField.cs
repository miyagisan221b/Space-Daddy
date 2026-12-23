using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SpaceDaddy.App;

/// <summary>The night sky behind the whole window. It only moves when you do, and takes on the colour of the drive you're in.</summary>
public sealed class StarField : FrameworkElement
{
    private const double Overscan = 0.15;
    private static readonly TimeSpan FadeTime = TimeSpan.FromSeconds(0.8);
    private static readonly double[] Depths = [0.35, 1];

    private readonly DrawingVisual[] _layers;
    private readonly ScaleTransform[] _zooms;
    private readonly TranslateTransform[] _shifts;
    private readonly List<ImageBrush> _tints = [];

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

    /// <summary>The colour of the sky right now, or null for the plain one.</summary>
    public double? Hue { get; private set; }

    /// <summary>How many tinted skies are showing. More than one only while they're changing over.</summary>
    internal int Tints => _tints.Count;

    public async Task TintAsync(double? hue)
    {
        if (hue == Hue) return;
        Hue = hue;
        var sky = hue is { } h ? await Task.Run(() => Nebula.SkyIn(h)) : null;
        // You may have moved on while it was being painted.
        if (hue != Hue) return;

        if (sky is not null)
        {
            _tints.Add(new(sky) { Opacity = 0 });
            InvalidateVisual();
        }
        // A new sky fades in over the last one. Going back to plain, whatever is there fades out.
        ImageBrush[] changing = sky is null ? [.. _tints] : [_tints[^1]];
        ImageBrush[] finished = [.. sky is null ? _tints : _tints.SkipLast(1)];
        var goal = sky is null ? 0 : 1;
        if (!IsVisible || !SystemParameters.ClientAreaAnimation)
        {
            foreach (var brush in changing) brush.Opacity = goal;
            Finish();
            return;
        }
        var fade = new DoubleAnimation(goal, FadeTime);
        fade.Completed += (_, _) => Finish();
        foreach (var brush in changing) brush.BeginAnimation(Brush.OpacityProperty, fade);

        void Finish()
        {
            _tints.RemoveAll(finished.Contains);
            InvalidateVisual();
        }
    }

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
        draw.DrawImage(Nebula.Sky, new Rect(RenderSize));
        foreach (var tint in _tints) draw.DrawRectangle(tint, null, new Rect(RenderSize));
    }
}
