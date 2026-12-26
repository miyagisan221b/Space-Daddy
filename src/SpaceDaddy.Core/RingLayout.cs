namespace SpaceDaddy.Core;

/// <summary>A circle in the room. X and Y are its middle, measured from the middle of the room.</summary>
public readonly record struct Disc(double X, double Y, double R);

/// <summary>The arithmetic behind the ring round each PC: packing its drives into a circle, and those circles into the window.</summary>
public static class RingLayout
{
    private const double GoldenAngle = 2.39996;
    private const double Gap = 10;
    private const int Turns = 4;
    private const int Pulls = 36;
    private const int MostSteps = 400;

    /// <summary>Huddles boxes together around 0,0.</summary>
    /// <returns>The boxes in the same order, and the size of the circle that holds them all.</returns>
    public static (Box[] Boxes, double Reach) Huddle(IReadOnlyList<(double Width, double Height)> sizes)
    {
        if (sizes.Count == 0) return ([], 0);
        return Enumerable.Range(0, sizes.Count == 1 ? 1 : Turns).Select(turn => HuddleFrom(sizes, turn)).MinBy(h => h.Reach);
    }

    private static (Box[] Boxes, double Reach) HuddleFrom(IReadOnlyList<(double Width, double Height)> sizes, double turn)
    {
        var far = sizes.Max(s => s.Width + s.Height);
        var boxes = sizes.Select((s, i) => new Box(far * Math.Sqrt(i) * Math.Cos(turn + i * GoldenAngle), far * Math.Sqrt(i) * Math.Sin(turn + i * GoldenAngle), s.Width, s.Height)).ToArray();
        for (var pull = 0; pull < Pulls; pull++)
        {
            for (var i = 0; i < boxes.Length; i++) boxes[i] = boxes[i] with { X = 0.9 * boxes[i].X, Y = 0.9 * boxes[i].Y };
            for (var step = 0; step < 6 && PartAll(boxes); step++) { }
        }
        for (var step = 0; step < MostSteps && PartAll(boxes); step++) { }

        // Walks towards whichever corner is furthest, in ever smaller steps, which ends at the middle of the smallest circle.
        var (x, y) = (0.0, 0.0);
        for (var step = 1; step <= 60; step++)
        {
            var corner = Furthest(boxes, x, y);
            (x, y) = (x + (corner.X - x) / (step + 1), y + (corner.Y - y) / (step + 1));
        }
        var end = Furthest(boxes, x, y);
        return ([.. boxes.Select(b => b with { X = b.X - x, Y = b.Y - y })], Apart(end.X, end.Y, x, y));
    }

    private static (double X, double Y) Furthest(Box[] boxes, double x, double y)
    {
        var (most, found) = (-1.0, (x, y));
        foreach (var box in boxes)
        {
            var corner = Corner(box, x, y);
            var apart = Apart(corner.X, corner.Y, x, y);
            if (apart > most) (most, found) = (apart, corner);
        }
        return found;
    }

    // The corner of a box that's furthest from a point.
    private static (double X, double Y) Corner(Box b, double x, double y) => (b.X + (b.X < x ? -1 : 1) * b.Width / 2, b.Y + (b.Y < y ? -1 : 1) * b.Height / 2);

    private static double Apart(double x1, double y1, double x2, double y2) => Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));

    private static bool PartAll(Box[] boxes)
    {
        var moved = false;
        for (var i = 0; i < boxes.Length; i++)
            for (var j = i + 1; j < boxes.Length; j++)
            {
                var (a, b) = (boxes[i], boxes[j]);
                var (overX, overY) = ((a.Width + b.Width) / 2 + Gap - Math.Abs(b.X - a.X), (a.Height + b.Height) / 2 + Gap - Math.Abs(b.Y - a.Y));
                if (overX <= 0.01 || overY <= 0.01) continue;
                moved = true;
                var (x, y) = overX < overY ? ((b.X < a.X ? -1 : 1) * (overX + 0.1) / 2, 0.0) : (0.0, (b.Y < a.Y ? -1 : 1) * (overY + 0.1) / 2);
                boxes[i] = a with { X = a.X - x, Y = a.Y - y };
                boxes[j] = b with { X = b.X + x, Y = b.Y + y };
            }
        return moved;
    }

    /// <summary>Finds room for circles of these sizes.</summary>
    /// <param name="radii">The first one goes on the left.</param>
    /// <returns>Circles that don't overlap, in the same order, or null when they won't fit.</returns>
    public static Disc[]? Spread(IReadOnlyList<double> radii, double width, double height)
    {
        if (radii.Any(r => 2 * r > Math.Min(width, height)) || radii.Sum(r => Math.PI * r * r) > 0.9 * width * height) return null;
        for (var turn = 0; turn < 3 * Turns; turn++)
            if (SpreadFrom(radii, width, height, turn) is { } discs) return discs;
        return null;
    }

    private static Disc[]? SpreadFrom(IReadOnlyList<double> radii, double width, double height, double turn)
    {
        var discs = radii.Select((r, i) => Inside(i == 0 && radii.Count > 1 ? new(-width, 0, r)
            : new(0.2 * width + 0.3 * width * Math.Cos(turn + i * GoldenAngle), 0.4 * height * Math.Sin(turn + i * GoldenAngle), r), width, height)).ToArray();
        for (var step = 0; step < MostSteps; step++)
        {
            var clear = true;
            for (var i = 0; i < discs.Length; i++)
                for (var j = i + 1; j < discs.Length; j++)
                {
                    var (a, b) = (discs[i], discs[j]);
                    var apart = Apart(a.X, a.Y, b.X, b.Y);
                    var over = a.R + b.R - apart;
                    if (over <= 0.01) continue;
                    clear = false;
                    var (x, y) = apart < 0.01 ? (1.0, 0.0) : ((b.X - a.X) / apart, (b.Y - a.Y) / apart);
                    // The smaller one does most of the moving.
                    var share = b.R * b.R / (a.R * a.R + b.R * b.R);
                    discs[i] = Inside(a with { X = a.X - x * (over + 0.1) * share, Y = a.Y - y * (over + 0.1) * share }, width, height);
                    discs[j] = Inside(b with { X = b.X + x * (over + 0.1) * (1 - share), Y = b.Y + y * (over + 0.1) * (1 - share) }, width, height);
                }
            if (clear) return discs;
        }
        return null;
    }

    private static Disc Inside(Disc d, double width, double height)
    {
        var (x, y) = (Math.Max(0, width / 2 - d.R), Math.Max(0, height / 2 - d.R));
        return d with { X = Math.Clamp(d.X, -x, x), Y = Math.Clamp(d.Y, -y, y) };
    }
}
