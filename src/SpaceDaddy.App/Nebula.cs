using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SpaceDaddy.App;

/// <summary>Soft clouds of gas, worked out once from layered noise and kept as pictures so they cost nothing to draw.</summary>
public static class Nebula
{
    private const int WispSize = 192;
    private const int WispKinds = 3;
    private const double ThickestWisp = 0.42;
    private const int SpiralSize = 448;
    private const double Winding = 2.6;
    private const int SkyWidth = 512;
    private const int SkyHeight = 320;
    private static readonly double[] Lattice = MakeLattice();
    private static readonly double[]?[] Shapes = new double[WispKinds][];
    private static readonly Dictionary<(int, int), ImageSource> Wisps = [];
    private static readonly Dictionary<(int, int), ImageSource> Spirals = [];
    private static readonly ConcurrentDictionary<int, ImageSource> Tinted = [];

    // Painted on first use. Doing it while this class is still being set up would leave the helper threads waiting for that to finish, forever.
    private static readonly Lazy<ImageSource> LazySky = new(MakeSky);

    /// <summary>The far background, meant to be stretched over the whole window.</summary>
    public static ImageSource Sky => LazySky.Value;

    /// <summary>A glow in a drive's colour to lay over the sky. It keeps to the edges, so it never mixes with the folders. Can be painted on any thread.</summary>
    public static ImageSource SkyIn(double hue) => Tinted.GetOrAdd((int)hue, h => MakeGlow(h));

    /// <summary>A cloud in one colour, fading out before its edges.</summary>
    public static ImageSource Wisp(double hue, int kind)
    {
        var key = ((int)hue, kind % WispKinds);
        if (Wisps.TryGetValue(key, out var known)) return known;
        var shape = Shapes[key.Item2] ??= MakeShape(key.Item2);
        var colour = Palette.Hsl(hue, 0.85, 0.58);
        return Wisps[key] = Picture(WispSize, WispSize, (x, y) => (colour.R, colour.G, colour.B, shape[y * WispSize + x]));
    }

    /// <summary>How far round the first arm of a spiral is, at this distance from the middle. The second is straight across from it.</summary>
    public static double ArmAt(double reach) => Winding * Math.Log(reach + 0.08);

    /// <summary>How far out a spiral is lit. It goes by area, so half full looks half full.</summary>
    public static double LitTo(double full) => Math.Sqrt(Math.Clamp(full, 0, 1));

    /// <summary>A galaxy seen from straight above, lit from the middle out as far as it's full. The rest is there, but dark.</summary>
    public static ImageSource Spiral(double hue, double full)
    {
        // In small steps, so a few more files don't mean a new picture.
        var key = ((int)hue, (int)Math.Round(50 * Math.Clamp(full, 0, 1)));
        if (Spirals.TryGetValue(key, out var known)) return known;
        var (gas, dark) = (Palette.Hsl(hue, 0.95, 0.6), Palette.Hsl(220, 0.25, 0.55));
        var lit = LitTo(key.Item2 / 50.0);
        return Spirals[key] = Picture(SpiralSize, SpiralSize, (x, y) =>
        {
            var (u, v) = (2.0 * x / SpiralSize - 1, 2.0 * y / SpiralSize - 1);
            var reach = Math.Sqrt(u * u + v * v);
            if (reach >= 1) return (0, 0, 0, 0);
            var arm = Math.Pow(0.5 + 0.5 * Math.Cos(2 * (Math.Atan2(v, u) - ArmAt(reach))), 1.8);
            var cloud = 0.25 + 1.5 * Layers(u * 5 + hue, v * 5 + 3);
            var edge = Math.Min(1, 4 * (1 - reach));
            var glow = 0.75 * Math.Exp(-reach / 0.2);
            var core = Math.Exp(-reach * reach / 0.012);
            var amount = edge * (0.1 + 0.85 * arm) * cloud * (1 - 0.45 * reach) + glow;
            var on = Math.Clamp((lit - reach) / 0.12 + 0.5, 0, 1);
            var white = Math.Clamp(core + 0.55 * glow + 0.25 * arm * cloud * (1 - reach), 0, 1) * on;
            return (Mix(dark.R, gas.R), Mix(dark.G, gas.G), Mix(dark.B, gas.B), amount * (0.26 + 0.74 * on) + core * on);

            byte Mix(byte off, byte colour) => (byte)Math.Clamp((off + (colour - off) * on) * (1 - white) + 255 * white, 0, 255);
        });
    }

    private static double[] MakeShape(int kind)
    {
        var shape = new double[WispSize * WispSize];
        Parallel.For(0, WispSize, y =>
        {
            for (var x = 0; x < WispSize; x++)
            {
                var (u, v) = (2.0 * x / WispSize - 1, 2.0 * y / WispSize - 1);
                var edge = Math.Max(0, 1 - u * u - v * v);
                var bend = Layers(u * 1.6 + 40 * kind, v * 1.6 + 9);
                shape[y * WispSize + x] = 0.62 * edge * edge * (0.22 + 1.5 * Math.Pow(Math.Max(0, Layers(u * 2.6 + 2.2 * bend + 17 * kind, v * 2.6 + 2.2 * bend) - 0.34), 1.25) * 1.9);
            }
        });
        // Some shapes come out far thicker than others, and would shout over the rest.
        var thin = Math.Min(1, ThickestWisp / shape.Max());
        return [.. shape.Select(s => s * thin)];
    }

    private static ImageSource MakeGlow(double hue)
    {
        // Dark cyan reads as green, so it leans towards blue.
        var colour = Palette.Hsl(hue is Palette.Cyan ? hue + 14 : hue, 0.75, 0.2);
        var grain = MakeGrain();
        return Picture(SkyWidth, SkyHeight, (x, y) =>
        {
            var (across, down) = (2.0 * x / SkyWidth - 1, 2.0 * y / SkyHeight - 1);
            var edge = Math.Clamp((Math.Pow(Math.Pow(across, 4) + Math.Pow(down, 4), 0.25) - 0.66) / 0.5, 0, 1);
            edge = edge * edge * (3 - 2 * edge);
            var cloud = 0.45 + 0.8 * Layers(3.2 * x / SkyWidth + 5, 2.0 * y / SkyHeight + 5);
            return (colour.R, colour.G, colour.B, edge * (0.85 * cloud + 0.04 * grain[y * SkyWidth + x]));
        });
    }

    // A little grain hides the steps between such dark colours.
    private static double[] MakeGrain()
    {
        var random = new Random(3);
        return [.. Enumerable.Range(0, SkyWidth * SkyHeight).Select(_ => random.NextDouble() - 0.5)];
    }

    private static ImageSource MakeSky()
    {
        var grain = MakeGrain();
        return Picture(SkyWidth, SkyHeight, (x, y) =>
        {
            var (u, v) = (3.2 * x / SkyWidth, 2.0 * y / SkyHeight);
            var bend = Layers(u + 5, v + 5);
            var gas = Math.Pow(Math.Clamp((Layers(u * 1.3 + 1.8 * bend, v * 1.3 + 1.8 * bend) - 0.42) * 2.6, 0, 1), 1.4);
            var warm = Math.Clamp((Layers(u * 0.8 + 30, v * 0.8 + 30) - 0.38) * 3.2, 0, 1);
            var shade = Math.Clamp(gas * 0.55, 0, 1);
            var speck = grain[y * SkyWidth + x];
            return (Level(11, 22 + 58 * warm), Level(14, 58 - 22 * warm), Level(24, 104), 1);

            byte Level(double dark, double bright) => (byte)Math.Clamp(dark + (bright - dark) * shade + speck * 2.4, 0, 255);
        });
    }

    private static ImageSource Picture(int width, int height, Func<int, int, (byte R, byte G, byte B, double A)> paint)
    {
        var pixels = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                var (r, g, b, a) = paint(x, y);
                a = Math.Clamp(a, 0, 1);
                var i = 4 * (y * width + x);
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)(b * a), (byte)(g * a), (byte)(r * a), (byte)(255 * a));
            }
        });
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        picture.Freeze();
        return picture;
    }

    private static double Layers(double x, double y)
    {
        double sum = 0, weight = 0.5;
        for (var i = 0; i < 5; i++, weight /= 2, x = x * 2.03 + 11.3, y = y * 2.03 + 7.1) sum += weight * Noise(x, y);
        return sum;
    }

    private static double Noise(double x, double y)
    {
        var (left, top) = ((int)Math.Floor(x), (int)Math.Floor(y));
        var (u, v) = (x - left, y - top);
        (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
        var above = At(left, top) * (1 - u) + At(left + 1, top) * u;
        var below = At(left, top + 1) * (1 - u) + At(left + 1, top + 1) * u;
        return above * (1 - v) + below * v;

        static double At(int x, int y) => Lattice[(y & 63) * 64 + (x & 63)];
    }

    private static double[] MakeLattice()
    {
        var random = new Random(11);
        return [.. Enumerable.Range(0, 64 * 64).Select(_ => random.NextDouble())];
    }
}
