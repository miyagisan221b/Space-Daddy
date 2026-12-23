using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SpaceDaddy.App;

public sealed record Written(Drawing Drawing, double Width, double Height);

/// <summary>Names for the sky, kept ready-made with a dark edge. Working that out for every name on every frame would make flying stutter.</summary>
public sealed class Lettering(Visual owner)
{
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly Typeface Display = new(new FontFamily("Bahnschrift, Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private readonly Dictionary<(string, int, bool, int, int), Written> _known = [];

    /// <param name="hue">For titles, which get their own colour and lettering. Leave out for plain white.</param>
    public Written Of(string text, int size, bool isBold, double alpha = 1, double? hue = null)
    {
        var level = (int)Math.Ceiling(4 * alpha);
        var key = (text, size, isBold, level, (int)(hue ?? -1));
        if (_known.TryGetValue(key, out var known)) return known;
        if (_known.Count > 2000) _known.Clear();

        var colour = hue is { } h ? Palette.Solid(h, 0.9, 0.76, level / 4.0) : Palette.Solid(216, 0.67, isBold ? 0.95 : 0.82, level / 4.0);
        var words = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, hue is not null ? Display : isBold ? Bold : Regular, size, colour, VisualTreeHelper.GetDpi(owner).PixelsPerDip)
        {
            MaxTextWidth = 190, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };
        var drawing = new DrawingGroup();
        using (var draw = drawing.Open())
        {
            draw.DrawGeometry(null, new Pen(Palette.Solid(226, 0.4, 0.05, 0.75), 3) { LineJoin = PenLineJoin.Round }, words.BuildGeometry(new Point()));
            draw.DrawText(words, new Point());
        }
        drawing.Freeze();
        return _known[key] = new(drawing, words.Width, words.Height);
    }

    public static void Write(DrawingContext draw, Written text, double left, double top)
    {
        draw.PushTransform(new TranslateTransform(left, top));
        draw.DrawDrawing(text.Drawing);
        draw.Pop();
    }
}
