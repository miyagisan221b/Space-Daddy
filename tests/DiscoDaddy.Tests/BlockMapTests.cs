using System.Windows;
using DiscoDaddy.App;
using DiscoDaddy.Core;

namespace DiscoDaddy.Tests;

public class BlockMapTests
{
    private static readonly FolderNode Drive = new Snapshot(@"C:\", DateTimeOffset.Now, 1, 1, new()
    {
        [@"C:\"] = 2_000_000, [@"C:\big"] = 1_000_000, [@"C:\big\inner"] = 900_000, [@"C:\mid"] = 50_000, [@"C:\small"] = 900, [@"C:\tiny"] = 1,
    }).ToTree();

    [Fact]
    public void Draws_tiny_blocks_without_crashing() => OnWindowsThread(() =>
    {
        foreach (var size in new[] { new Size(900, 600), new Size(40, 30), new Size(5, 5) }) MapOf(size, 4);
    });

    [Fact]
    public void Click_picks_double_click_opens_and_scroll_moves_one_level() => OnWindowsThread(() =>
    {
        var map = MapOf(new Size(900, 600), 2);
        var onInner = Points().First(p => Picks(map, p) == @"C:\big\inner");
        var onTitle = Points().First(p => Picks(map, p) == @"C:\big");

        var seen = new List<string>();
        map.Picked += s => seen.Add($"picked {s.Path}");
        map.Opened += s => seen.Add($"opened {s.Path}");
        map.WentUp += () => seen.Add("up");
        map.Press(onInner, 1);
        map.Press(onInner, 2);
        map.Press(onTitle, 2);
        map.Scroll(onInner, 120);
        map.Scroll(onInner, -120);

        Assert.Equal([@"picked C:\big\inner", @"opened C:\big\inner", @"opened C:\big", @"opened C:\big", "up"], seen);
    });

    [Theory]
    [InlineData(@"C:\Windows\Temp", true)]
    [InlineData(@"C:\Program Files\Thing", true)]
    [InlineData(@"C:\Users", true)]
    [InlineData(@"C:\$Recycle.Bin\S-1", true)]
    [InlineData(@"C:\WindowsOld", false)]
    [InlineData(@"C:\Code\Thing", false)]
    public void Never_offers_to_remove_what_Windows_needs(string path, bool isProtected)
    {
        var tree = new Snapshot(@"C:\", DateTimeOffset.Now, 1, 1, new() { [@"C:\"] = 9, [Path.GetDirectoryName(path)!] = 9, [path] = 9 }).ToTree();
        var folder = tree.Nearest(path);

        Assert.Equal(path, folder.Path);
        Assert.Equal(isProtected, Spot.For(folder, 9).IsProtected);
    }

    private static IEnumerable<Point> Points() => from x in Enumerable.Range(0, 90) from y in Enumerable.Range(0, 60) select new Point(10 * x + 5, 10 * y + 5);

    private static string? Picks(BlockMap map, Point point)
    {
        string? path = null;
        void Note(Spot s) => path = s.Path;
        map.Picked += Note;
        map.Press(point, 1);
        map.Picked -= Note;
        return path;
    }

    private static BlockMap MapOf(Size size, int levels)
    {
        var map = new BlockMap();
        map.Show(Drive, levels);
        map.Measure(size);
        map.Arrange(new Rect(size));
        // WPF only reports the new size, and draws the blocks for it, once layout has finished.
        map.UpdateLayout();
        Assert.True(map.BlockCount > 0);
        return map;
    }

    private static void OnWindowsThread(Action test)
    {
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                problem = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(problem is null, problem?.ToString());
    }
}
