namespace SpaceDaddy.Core;

/// <summary>Where one thing sits on the chart. X and Y are its middle, measured from the middle of the chart.</summary>
public readonly record struct Box(double X, double Y, double Width, double Height);

/// <summary>The arithmetic behind the star chart: spreading things out, and joining stars into constellations.</summary>
public static class ChartLayout
{
    private const double GoldenAngle = 2.39996;
    private const double Gap = 10;
    private const int MostSteps = 500;

    /// <param name="sizes">Biggest first. The first one stays closest to the middle.</param>
    /// <returns>Boxes that don't overlap, in the same order, or null when they won't fit.</returns>
    public static Box[]? Spread(IReadOnlyList<(double Width, double Height)> sizes, double width, double height, double turn)
    {
        var boxes = sizes.Select((s, i) =>
        {
            var reach = i == 0 ? 0 : 0.35 + 0.6 * Math.Sqrt((double)i / sizes.Count);
            return Inside(new(reach * width / 2 * Math.Cos(turn + i * GoldenAngle), reach * height / 2 * Math.Sin(turn + i * GoldenAngle), s.Width, s.Height), width, height);
        }).ToArray();
        if (boxes.Any(b => b.Width > width || b.Height > height)) return null;

        for (var step = 0; step < MostSteps; step++)
        {
            var clear = true;
            for (var i = 0; i < boxes.Length; i++)
                for (var j = i + 1; j < boxes.Length; j++)
                    if (Part(ref boxes[i], ref boxes[j], width, height)) clear = false;
            if (clear) return boxes;
        }
        return null;
    }

    // Pushes two boxes apart the short way. The smaller one does most of the moving.
    private static bool Part(ref Box a, ref Box b, double width, double height)
    {
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var overX = (a.Width + b.Width) / 2 + Gap - Math.Abs(dx);
        var overY = (a.Height + b.Height) / 2 + Gap - Math.Abs(dy);
        if (overX <= 0.01 || overY <= 0.01) return false;

        var share = b.Width * b.Height / (a.Width * a.Height + b.Width * b.Height);
        var (x, y) = overX / width < overY / height ? ((dx < 0 ? -1 : 1) * (overX + 0.1), 0d) : (0d, (dy < 0 ? -1 : 1) * (overY + 0.1));
        a = Inside(a with { X = a.X - x * share, Y = a.Y - y * share }, width, height);
        b = Inside(b with { X = b.X + x * (1 - share), Y = b.Y + y * (1 - share) }, width, height);
        return true;
    }

    private static Box Inside(Box box, double width, double height)
    {
        var (x, y) = (Math.Max(0, (width - box.Width) / 2), Math.Max(0, (height - box.Height) / 2));
        return box with { X = Math.Clamp(box.X, -x, x), Y = Math.Clamp(box.Y, -y, y) };
    }

    /// <summary>Joins every star with the shortest lines that do it, which never cross, plus one more to close a shape when there's room.</summary>
    public static (int From, int To)[] Join(IReadOnlyList<(double X, double Y)> stars)
    {
        var lines = new List<(int From, int To)>();
        var joined = new List<int> { 0 };
        while (joined.Count < stars.Count)
        {
            var next = (from a in joined from b in Enumerable.Range(0, stars.Count) where !joined.Contains(b) orderby Apart(a, b) select (a, b)).First();
            lines.Add(next);
            joined.Add(next.b);
        }
        if (stars.Count < 4) return [.. lines];

        var extra = from a in Enumerable.Range(0, stars.Count) from b in Enumerable.Range(a + 1, stars.Count - a - 1)
                    where !lines.Contains((a, b)) && !lines.Contains((b, a)) && !lines.Exists(l => Cross(stars[a], stars[b], stars[l.From], stars[l.To]))
                    orderby Apart(a, b) select (a, b);
        return [.. lines, .. extra.Take(1)];

        double Apart(int a, int b) => (stars[a].X - stars[b].X) * (stars[a].X - stars[b].X) + (stars[a].Y - stars[b].Y) * (stars[a].Y - stars[b].Y);
    }

    /// <summary>Whether two lines cross. Meeting at an end doesn't count.</summary>
    public static bool Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        return Side(a, b, c) * Side(a, b, d) < -1e-12 && Side(c, d, a) * Side(c, d, b) < -1e-12;

        static double Side((double X, double Y) from, (double X, double Y) to, (double X, double Y) p) => (to.X - from.X) * (p.Y - from.Y) - (to.Y - from.Y) * (p.X - from.X);
    }
}
