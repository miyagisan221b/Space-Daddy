using System.Windows;
using System.Windows.Media;

namespace SpaceDaddy.App;

/// <summary>A thin ring that fills up as a drive does.</summary>
public sealed class Gauge : FrameworkElement
{
    private const double Thickness = 3.5;

    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(nameof(Percent), typeof(double), typeof(Gauge), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ColourProperty = DependencyProperty.Register(nameof(Colour), typeof(Brush), typeof(Gauge), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Percent { get => (double)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }
    public Brush Colour { get => (Brush)GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    protected override void OnRender(DrawingContext draw)
    {
        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = Math.Min(centre.X, centre.Y) - Thickness / 2;
        if (r <= 0) return;
        draw.DrawEllipse(null, new Pen(Palette.Solid(230, 0.4, 0.8, 0.15), Thickness), centre, r, r);

        var angle = Math.Tau * Math.Clamp(Percent / 100, 0.001, 0.999);
        var arc = new StreamGeometry();
        using (var path = arc.Open())
        {
            path.BeginFigure(new(centre.X, centre.Y - r), false, false);
            path.ArcTo(new(centre.X + r * Math.Sin(angle), centre.Y - r * Math.Cos(angle)), new(r, r), 0, angle > Math.PI, SweepDirection.Clockwise, true, false);
        }
        arc.Freeze();
        draw.DrawGeometry(null, new Pen(Colour, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
    }
}
