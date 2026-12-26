using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Preview;

/// <summary>Ten minutes of made-up readings, so the pictures show nobody's real PCs.</summary>
internal static class MadeUpReadings
{
    private const long GB = 1024L * 1024 * 1024;

    public static void Fill(MapView map)
    {
        var now = DateTimeOffset.Now;
        foreach (var pc in map.Live.Pcs)
        {
            var (cpu, gpu, used, total) = pc.Pc switch { "attic-pc" => (4, 0, 8.3, 29), "studio" => (94, 0, 9.8, 11), _ => (19, 62, 21.4, 64) };
            if (pc.Pc == "media-box")
            {
                pc.LastSeen = now.Date.AddHours(-5.3);
                pc.Become(PcState.Away);
                continue;
            }
            for (var i = 299; i >= 0; i--)
            {
                IReadOnlyList<GpuVitals> cards = pc.Pc switch { "attic-pc" => [new("Radeon", null, true)], "studio" => [], _ => [new("GeForce RTX", Wave(gpu, 9, i, 40))] };
                pc.Take(new(now.AddSeconds(-2 * i), Wave(cpu, cpu > 90 ? 4 : cpu / 3.0, i, 23), cards, (long)((used - i * 0.0008) * GB), total * GB));
            }
        }
        map.Readings = new(["attic-pc", "studio", "media-box"]);
    }

    // Two slow waves and a little shake, the same every time.
    private static double Wave(double middle, double swing, int i, double length) => Math.Clamp(middle + swing * (0.55 * Math.Sin(i / length) + 0.3 * Math.Sin(i / (length / 3.7)) + 0.25 * Math.Sin(i * 12.9898)), 0, 100);
}
