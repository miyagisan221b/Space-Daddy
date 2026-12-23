using System.Windows;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class ChartTests
{
    private static readonly Size Room = new(1000, 760);

    private static FolderNode Drive() => new Snapshot(@"C:\", DateTimeOffset.Now, 1, 1, new()
    {
        [@"C:\"] = 2600, [@"C:\Code"] = 800, [@"C:\Code\Big"] = 500, [@"C:\Code\Big\Deep"] = 300, [@"C:\Code\Small"] = 200, [@"C:\Leaf"] = 700, [@"C:\Tiny"] = 1,
        [@"C:\Steam"] = 1000, [@"C:\Steam\apps"] = 995, [@"C:\Steam\apps\common"] = 994, [@"C:\Steam\apps\common\One"] = 600, [@"C:\Steam\apps\common\Two"] = 390,
    }).ToTree();

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(16)]
    public void Things_are_spread_out_inside_the_room_without_overlapping(int count)
    {
        var random = new Random(count);
        (double, double)[] sizes = [.. Enumerable.Range(0, count).Select(_ => (60 + 120 * random.NextDouble(), 40 + 60 * random.NextDouble())).OrderDescending()];
        var boxes = ChartLayout.Spread(sizes, 1000, 700, 1);

        Assert.NotNull(boxes);
        Assert.Equal(count, boxes.Length);
        Assert.All(boxes, b => Assert.True(Math.Abs(b.X) + b.Width / 2 <= 500.01 && Math.Abs(b.Y) + b.Height / 2 <= 350.01));
        for (var i = 0; i < count; i++)
            for (var j = 0; j < i; j++)
                Assert.True(Math.Abs(boxes[i].X - boxes[j].X) >= (boxes[i].Width + boxes[j].Width) / 2 || Math.Abs(boxes[i].Y - boxes[j].Y) >= (boxes[i].Height + boxes[j].Height) / 2);
    }

    [Fact]
    public void Says_so_when_things_cannot_fit() => Assert.Null(ChartLayout.Spread([(80, 80), (80, 80)], 100, 100, 0));

    [Fact]
    public void Lines_reach_every_star_and_never_cross()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            (double X, double Y)[] stars = [.. Enumerable.Range(0, 2 + seed % 7).Select(_ => (random.NextDouble(), random.NextDouble()))];
            var lines = ChartLayout.Join(stars);

            var reached = new HashSet<int> { 0 };
            for (var i = 0; i < stars.Length; i++)
                foreach (var (from, to) in lines)
                    if (reached.Contains(from) || reached.Contains(to)) reached.UnionWith([from, to]);
            Assert.Equal(stars.Length, reached.Count);
            foreach (var a in lines)
                foreach (var b in lines)
                    Assert.False(ChartLayout.Cross(stars[a.From], stars[a.To], stars[b.From], stars[b.To]));
        }
    }

    [Fact]
    public void Bigger_things_get_bigger_stars_and_wrappers_are_skipped()
    {
        var chart = StarChart.Of(Drive(), 900, 700);
        var stars = chart.Constellations.SelectMany(c => c.Stars).ToList();

        Assert.Equal(stars.OrderByDescending(s => s.Spot.Bytes).Select(s => s.Spot.Path), stars.OrderByDescending(s => s.Size).ThenByDescending(s => s.Spot.Bytes).Select(s => s.Spot.Path));
        Assert.Contains(stars, s => s.Spot.Path == @"C:\Steam\apps\common\One");
        Assert.DoesNotContain(stars, s => s.Spot.Path is @"C:\Steam\apps" or @"C:\Steam\apps\common");
        Assert.Equal(@"C:\Steam\apps\common\One", chart.Sun?.Spot.Path);
    }

    [Fact]
    public void The_same_folder_always_looks_the_same() =>
        Assert.Equal(StarChart.Of(Drive(), 900, 700).Constellations.Select(c => (c.X, c.Y)), StarChart.Of(Drive(), 900, 700).Constellations.Select(c => (c.X, c.Y)));

    [Fact]
    public void Click_picks_and_double_click_opens() => Sta.Run(() =>
    {
        var chart = ChartOf(Drive(), Room);
        var seen = Seen(chart);
        Assert.Contains(@"C:\Leaf", seen.Keys);
        Assert.Contains(@"C:\Code", seen.Keys);
        Assert.Contains(@"C:\Code\Big", seen.Keys);

        var opened = new List<string?>();
        chart.Opened += s => opened.Add(s.Path);
        chart.Press(seen[@"C:\Code\Big"], 2);
        Assert.Equal([@"C:\Code\Big"], opened);
    });

    [Fact]
    public void Scrolling_far_enough_goes_in_and_back_out() => Sta.Run(() =>
    {
        var chart = ChartOf(Drive(), Room);
        var arrived = new List<string>();
        chart.Arrived += f => arrived.Add(f.Path);
        var steam = Seen(chart)[@"C:\Steam"];

        for (var i = 0; i < 12 && arrived.Count == 0; i++) Zoom(chart, steam, 120);
        Assert.Equal([@"C:\Steam"], arrived);
        for (var i = 0; i < 12 && arrived.Count == 1; i++) Zoom(chart, new(500, 380), -120);
        Assert.Equal([@"C:\Steam", @"C:\"], arrived);
        // Above a drive is the rest of your drives.
        var left = 0;
        chart.LeftDrive += () => left++;
        for (var i = 0; i < 12 && left == 0; i++) Zoom(chart, new(500, 380), -120);
        Assert.Equal(1, left);
        Assert.Equal(2, arrived.Count);
        Assert.Contains(@"C:\Leaf", Seen(chart).Keys);
    });

    [Fact]
    public async Task Clouds_get_painted_without_locking_up() =>
        await Task.Run(() => (Nebula.Sky, Nebula.Wisp(200, 1))).WaitAsync(TimeSpan.FromSeconds(20));

    [Fact]
    public void Removed_folders_leave_the_chart() => Sta.Run(() =>
    {
        var drive = Drive();
        var chart = ChartOf(drive, Room);
        drive.Remove(drive.Nearest(@"C:\Leaf"));
        chart.Forget();
        chart.UpdateLayout();
        Assert.DoesNotContain(@"C:\Leaf", Seen(chart).Keys);
    });

    [Fact]
    public void Hiding_the_chart_and_bringing_it_back_keeps_your_place() => Sta.Run(() =>
    {
        var drive = Drive();
        var chart = ChartOf(drive, Room);
        chart.Covered = new(300, 0, 0, 0);
        chart.GoTo(drive.Nearest(@"C:\Code"));
        chart.UpdateLayout();
        var before = Seen(chart);

        chart.Visibility = Visibility.Collapsed;
        chart.Covered = new(1000, 0, 0, 0);
        chart.UpdateLayout();
        chart.Visibility = Visibility.Visible;
        chart.Measure(Room);
        chart.Arrange(new Rect(Room));
        chart.Covered = new(300, 0, 0, 0);
        chart.UpdateLayout();

        Assert.NotEmpty(before);
        Assert.Equal(before, Seen(chart));
    });

    [Fact]
    public void Draws_at_any_size_and_with_nothing_in_it() => Sta.Run(() =>
    {
        foreach (var size in new[] { new Size(1600, 900), new Size(40, 30), new Size(5, 5), new Size(0, 0) }) ChartOf(Drive(), size);
        ChartOf(new Snapshot(@"C:\", DateTimeOffset.Now, 1, 1, new() { [@"C:\"] = 0 }).ToTree(), Room);
    });

    private static void Zoom(ChartView chart, Point at, int delta)
    {
        chart.Zoom(at, delta);
        chart.UpdateLayout();
    }

    /// <summary>Clicks all over and notes what each spot picks.</summary>
    private static Dictionary<string, Point> Seen(ChartView chart)
    {
        var seen = new Dictionary<string, Point>();
        var at = new Point();
        void Note(Spot? s)
        {
            if (s?.Path is { } path) seen[path] = at;
        }
        chart.Picked += Note;
        for (at.X = 2; at.X < chart.ActualWidth; at.X += 6)
            for (at.Y = 2; at.Y < chart.ActualHeight; at.Y += 6)
                chart.Press(at, 1);
        chart.Picked -= Note;
        return seen;
    }

    private static ChartView ChartOf(FolderNode folder, Size size)
    {
        var chart = new ChartView();
        chart.GoTo(folder);
        chart.Measure(size);
        chart.Arrange(new Rect(size));
        chart.UpdateLayout();
        return chart;
    }
}
