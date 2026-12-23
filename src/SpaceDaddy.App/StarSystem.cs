using System.Runtime.CompilerServices;
using System.Windows;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

public sealed record Body(Spot Spot, double X, double Y, double R);

/// <summary>What's inside one folder, laid out in a circle of radius 1 around 0,0.</summary>
public sealed record StarSystem(Body[] Bodies, Point[] Dust)
{
    // Leaves a rim for the folder's own name along the top. A drive has no name up there, so it only needs room for the name of whatever is highest in it.
    private const double Room = 0.84;
    private const double DriveRoom = 0.92;
    private const double Drop = 0.05;
    private const int MostBodies = 150;
    private const int DustCount = 80;

    public static StarSystem Of(FolderNode folder)
    {
        var random = new Random(folder.Name.Aggregate(17, (sum, letter) => unchecked(sum * 31 + letter)));
        var turn = random.NextDouble() * Math.Tau;
        var spots = Spot.Inside(folder.Contents).Where(s => s.Path is not null).Take(MostBodies).ToList();
        var circles = SpiralLayout.Arrange([.. spots.Select(s => s.Bytes)], turn);
        var isDrive = folder.Above is null;
        var room = isDrive ? DriveRoom : Room;
        // Nothing is drawn around a drive, so what's in it has to look centred by itself.
        var (left, top) = isDrive && circles.Any() ? (Off(circles.Min(c => c.X - c.R), circles.Max(c => c.X + c.R)), Off(circles.Min(c => c.Y - c.R), circles.Max(c => c.Y + c.R))) : (0, 0);
        return new([.. spots.Zip(circles, (s, c) => new Body(s, (c.X - left) * room, (c.Y - top) * room + Drop, c.R * room))], [.. Enumerable.Range(0, DustCount).Select(i => Speck(random, turn, i))]);

        static double Off(double from, double to) => (from + to) / 2;
    }

    private static Point Speck(Random random, double turn, int index)
    {
        var along = random.NextDouble();
        var angle = turn + index % 3 * Math.Tau / 3 + along * 2.6 + (random.NextDouble() - 0.5) * 0.5;
        var reach = 0.06 + 0.86 * along + (random.NextDouble() - 0.5) * 0.08;
        return new(reach * Math.Cos(angle), reach * Math.Sin(angle));
    }
}

/// <summary>Each folder keeps one colour for as long as it's loaded. Things inside it are close relatives of that colour.</summary>
public static class Hues
{
    private static readonly double[] TopLevel = [Palette.Cyan, Palette.Violet, Palette.Amber, Palette.Teal, 222, 320, Palette.Gold, 285, 205, 12];
    private static readonly ConditionalWeakTable<FolderNode, object> Known = [];

    public static double Of(FolderNode folder)
    {
        folder = folder.Outer;
        if (folder.Above is not { } above) return Palette.HueOf(folder.Name);
        if (!Known.TryGetValue(folder, out _)) Spot.Inside(above.Contents);
        return Known.TryGetValue(folder, out var hue) ? (double)hue : Palette.HueOf(folder.Path);
    }

    public static double ForChild(FolderNode parent, int index, FolderNode? child)
    {
        var hue = parent.Outer.Parent is null ? TopLevel[index % TopLevel.Length] : (Of(parent) + (index % 5 - 2) * 9 + 360) % 360;
        return child is null ? hue : (double)Known.GetValue(child, _ => hue);
    }
}
