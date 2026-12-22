using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <param name="Size">How far its points reach, in pixels. Bigger means more space.</param>
public sealed record Star(Spot Spot, double X, double Y, double Size);

/// <summary>One thing in the folder you're in. Its first star is the thing itself, and the rest are the biggest things inside it.</summary>
public sealed record Constellation(Spot Spot, Star[] Stars, (int From, int To)[] Lines, double X, double Y, double Reach, bool IsNamed)
{
    public bool IsBin { get; } = Spot.Name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase);
    public string Title => IsBin ? "RECYCLE BIN" : Spot.Name.ToUpperInvariant();
}

/// <summary>A folder drawn as a star chart, laid out in pixels around 0,0 to fit the room it's given.</summary>
public sealed record StarChart(FolderNode Folder, Constellation[] Constellations, Star? Sun)
{
    private const int MostShapes = 9;
    private const int MostNamed = 16;
    private const int MostThings = 60;
    private const int MostInside = 6;
    private const double WorthAShape = 0.008;
    private const double WorthAStar = 0.02;
    private const double WorthAFirstFew = 0.003;
    private const int FirstFew = 4;
    private const double TitleRoom = 40;
    private const double Smallest = 5;
    private const double Largest = 34;
    private const double LargestShare = 0.058;

    public static StarChart Of(FolderNode folder, double width, double height)
    {
        var things = Spot.Inside(folder.Contents).Where(s => s.Path is not null).Take(MostThings).ToList();
        if (things.Count == 0) return new(folder, [], null);

        double most = things[0].Bytes;
        var random = new Random(Seed(folder.Name));
        var turn = random.NextDouble() * Math.Tau;
        // In a small window the stars shrink too, or they'd bump into each other.
        var largest = Math.Clamp(LargestShare * Math.Min(width, height), 2 * Smallest, Largest);
        var named = things.Take(MostNamed).Select((s, i) => (Spot: s, IsShape: i < MostShapes && s.Folder is { HasInside: true } && s.Bytes >= WorthAShape * folder.TotalBytes, Weight: 0.42 + 0.58 * Math.Sqrt(s.Bytes / most))).ToList();
        var shapes = named.Where(n => n.IsShape).Sum(n => n.Weight * n.Weight);
        var unit = Math.Min(Math.Sqrt(0.8 * width * height / (6 * Math.Max(0.5, shapes))), 0.4 * Math.Min(width, height));

        // Start generous and tighten until it all fits, trying a different turn each time.
        Box[]? boxes = null;
        for (var attempt = 0; boxes is null && attempt < 24; attempt++)
        {
            if (attempt > 0) unit *= 0.94;
            boxes = ChartLayout.Spread([.. named.Select(n => n.IsShape ? (3 * unit * n.Weight, 1.9 * unit * n.Weight + TitleRoom) : (Math.Clamp(22 + 7.0 * n.Spot.Name.Length, 80, 170), 2 * SizeOf(n.Spot) + TitleRoom))], width, height, turn + attempt);
        }
        // Too small a window for names at all: a plain ring still shows what's there.
        boxes ??= [.. named.Select((_, i) => new Box(i == 0 ? 0 : 0.35 * width * Math.Cos(turn + i), i == 0 ? 0 : 0.35 * height * Math.Sin(turn + i), 1, 1))];

        var placed = named.Zip(boxes, (n, b) => n.IsShape ? Shape(n.Spot, b, unit * n.Weight) : Lone(n.Spot, b.X, b.Y, true)).ToList();
        foreach (var spot in things.Skip(MostNamed)) placed.Add(Faint(spot));
        return new(folder, [.. placed], placed[0].Stars.Skip(1).Append(placed[0].Stars[0]).First());

        double SizeOf(Spot spot) => Smallest + (largest - Smallest) * Math.Sqrt(Math.Min(1, spot.Bytes / most));

        Constellation Lone(Spot spot, double x, double y, bool isNamed) => new(spot, [new(spot, x, y, SizeOf(spot))], [], x, y, SizeOf(spot), isNamed);

        Constellation Shape(Spot spot, Box box, double reach)
        {
            var own = new Random(Seed(spot.Name));
            var inside = Spot.Inside(spot.Folder!.Contents).Where(s => s.Path is not null).Where((s, i) => s.Bytes >= (i < FirstFew ? WorthAFirstFew : WorthAStar) * spot.Bytes).Take(MostInside).ToList();
            var at = new List<(double X, double Y)> { (0.5 * own.NextDouble() - 0.25, 0.5 * own.NextDouble() - 0.25) };
            // Each star takes the roomiest of a few random places, which looks scattered but never bunches up.
            foreach (var _ in inside) at.Add(Enumerable.Range(0, 14).Select(_ => Somewhere(own)).MaxBy(p => at.Min(q => Math.Pow(p.X - q.X, 2) + Math.Pow(p.Y - q.Y, 2))));
            // The box also holds the title along its top.
            var middle = box.Y + TitleRoom / 2;
            Star[] stars = [.. inside.Prepend(spot).Zip(at, (s, p) => new Star(s, box.X + p.X * reach * 1.12, middle + p.Y * reach * 0.8, SizeOf(s)))];
            return new(spot, stars, ChartLayout.Join(at), box.X, middle, reach, true);
        }

        Constellation Faint(Spot spot)
        {
            var at = Enumerable.Range(0, 20).Select(_ => (X: (random.NextDouble() - 0.5) * width, Y: (random.NextDouble() - 0.5) * height))
                .MaxBy(p => placed.Min(c => Math.Sqrt(Math.Pow(p.X - c.X, 2) + Math.Pow(p.Y - c.Y, 2)) - c.Reach));
            return Lone(spot, at.X, at.Y, false);
        }
    }

    private static (double X, double Y) Somewhere(Random random)
    {
        var (angle, reach) = (random.NextDouble() * Math.Tau, Math.Sqrt(0.15 + 0.8 * random.NextDouble()));
        return (reach * Math.Cos(angle), reach * Math.Sin(angle));
    }

    // The same folder always gets the same shape, so you come to know it by sight.
    private static int Seed(string name) => name.Aggregate(17, (sum, letter) => unchecked(sum * 31 + letter));
}
