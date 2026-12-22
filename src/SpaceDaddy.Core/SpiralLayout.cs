namespace SpaceDaddy.Core;

public readonly record struct Circle(double X, double Y, double R);

/// <summary>Lays things out like a spiral galaxy: the biggest in the middle, the rest winding outwards. Areas match sizes.</summary>
public static class SpiralLayout
{
    private const double OnlyChild = 0.8;
    private const int Arms = 3;

    /// <param name="sizes">Biggest first.</param>
    /// <param name="turn">Rotates the whole thing, in radians, so no two galaxies look alike.</param>
    /// <returns>Circles inside a circle of radius 1 around 0,0, in the same order.</returns>
    public static Circle[] Arrange(IReadOnlyList<long> sizes, double turn)
    {
        if (sizes.Count == 0) return [];
        if (sizes.Count == 1) return [new(0, 0, OnlyChild)];

        var core = Math.Sqrt(sizes[0]);
        var placed = new List<Circle>(sizes.Count) { new(0, 0, core) };
        for (var i = 1; i < sizes.Count; i++)
        {
            var r = Math.Max(Math.Sqrt(sizes[i]), 0.012 * core);
            // Whichever arm has room closest to the middle, starting from a different one each time so they fill evenly.
            placed.Add(Enumerable.Range(i, Arms).Select(arm => FirstGap(placed, r, core, turn + arm % Arms * Math.Tau / Arms)).MinBy(c => c.X * c.X + c.Y * c.Y));
        }
        return FitToUnit(placed);
    }

    private static Circle FirstGap(List<Circle> placed, double r, double core, double start)
    {
        for (var t = 0d; ; )
        {
            var reach = core + r * 1.2 + 0.03 * core + 0.17 * core * t;
            var spot = new Circle(reach * Math.Cos(start + t), reach * Math.Sin(start + t), r);
            if (placed.TrueForAll(p => IsClear(p, spot, 0.02 * core))) return spot;
            t += Math.Max(0.02, 0.35 * r / reach);
        }
    }

    private static bool IsClear(Circle a, Circle b, double gap)
    {
        var apart = a.R + b.R + gap + 0.12 * Math.Min(a.R, b.R);
        var (x, y) = (a.X - b.X, a.Y - b.Y);
        return x * x + y * y >= apart * apart;
    }

    // Finds a near-smallest circle around everything by repeatedly stepping towards whatever sticks out furthest.
    private static Circle[] FitToUnit(List<Circle> circles)
    {
        double x = 0, y = 0;
        for (var step = 1; step <= 300; step++)
        {
            var far = circles.MaxBy(c => Reach(c, x, y));
            var distance = Math.Max(1e-9, Math.Sqrt((far.X - x) * (far.X - x) + (far.Y - y) * (far.Y - y)));
            var stretch = 1 + far.R / distance;
            x += (far.X - x) * stretch / (step + 1);
            y += (far.Y - y) * stretch / (step + 1);
        }
        var radius = circles.Max(c => Reach(c, x, y));
        return [.. circles.Select(c => new Circle((c.X - x) / radius, (c.Y - y) / radius, c.R / radius))];
    }

    private static double Reach(Circle c, double x, double y) => Math.Sqrt((c.X - x) * (c.X - x) + (c.Y - y) * (c.Y - y)) + c.R;
}
