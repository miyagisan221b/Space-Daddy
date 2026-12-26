using System.Windows;
using System.Windows.Controls;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class RingLayoutTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(14)]
    public void Everything_huddles_inside_the_circle_without_touching(int count)
    {
        var random = new Random(count);
        (double Width, double Height)[] sizes = [.. Enumerable.Range(0, count).Select(_ => (60 + 160 * random.NextDouble(), 50 + 90 * random.NextDouble()))];
        var (boxes, reach) = RingLayout.Huddle(sizes);

        Assert.Equal(sizes, boxes.Select(b => (b.Width, b.Height)));
        Assert.All(boxes, b => Assert.True(Math.Sqrt(Math.Pow(Math.Abs(b.X) + b.Width / 2, 2) + Math.Pow(Math.Abs(b.Y) + b.Height / 2, 2)) <= reach + 0.01));
        for (var i = 0; i < count; i++)
            for (var j = 0; j < i; j++)
                Assert.True(Math.Abs(boxes[i].X - boxes[j].X) >= (sizes[i].Width + sizes[j].Width) / 2 || Math.Abs(boxes[i].Y - boxes[j].Y) >= (sizes[i].Height + sizes[j].Height) / 2);
        // A circle that's mostly empty would waste the window.
        Assert.True(Math.PI * reach * reach < 4.5 * sizes.Sum(s => s.Width * s.Height));
    }

    [Fact]
    public void Nothing_to_huddle_is_fine() => Assert.Empty(RingLayout.Huddle([]).Boxes);

    [Theory]
    [InlineData("250 150 95 110")]
    [InlineData("80 80 80 80 80 80 80 80")]
    [InlineData("300")]
    public void Circles_find_room_without_touching(string sizes)
    {
        double[] radii = [.. sizes.Split(' ').Select(double.Parse)];
        var discs = RingLayout.Spread(radii, 1000, 640);
        Assert.NotNull(discs);
        Assert.Equal(radii, discs.Select(d => d.R));
        Assert.All(discs, d => Assert.True(Math.Abs(d.X) + d.R <= 500.01 && Math.Abs(d.Y) + d.R <= 320.01));
        for (var i = 0; i < discs.Length; i++)
            for (var j = 0; j < i; j++)
                Assert.True(Math.Sqrt(Math.Pow(discs[i].X - discs[j].X, 2) + Math.Pow(discs[i].Y - discs[j].Y, 2)) >= discs[i].R + discs[j].R - 0.02);
    }

    [Fact]
    public void Says_so_when_circles_cannot_fit()
    {
        Assert.Null(RingLayout.Spread([300, 300], 1000, 640));
        Assert.Null(RingLayout.Spread([330], 1000, 640));
    }
}

public class RingTests
{
    private const long TB = 1024L * 1024 * 1024 * 1024;
    private const string Attic = @"\\attic-pc\:";
    private const string AtticData = @"\\attic-pc\:data";
    private const string Shed = @"\\shed-pc\:";

    private static readonly DriveLook[] Mine = [new(@"C:\", "Windows", TB, TB / 2), new(@"D:\", "Games", 4 * TB, TB / 5)];
    private static readonly DriveLook[] Everyone = [.. Mine, new(Attic, "", TB / 2, TB / 4), new(AtticData, "", 3 * TB, TB), new(Shed, "", TB, TB / 3, true)];

    [Fact]
    public void Each_drive_sits_in_the_ring_of_its_own_pc() => Sta.Run(() =>
    {
        var cosmos = CosmosOf(Everyone);
        var seen = Seen(cosmos);
        Assert.Equal(Everyone.Select(d => d.Root).Order(), seen.Keys.Order());
        foreach (var (root, places) in seen)
            Assert.All(places.Where((_, i) => i % 7 == 0), p => Assert.Equal(Pc.Of(root), cosmos.PcAt(p)));
    });

    [Fact]
    public void Only_this_pc_has_no_rings() => Sta.Run(() =>
    {
        var cosmos = CosmosOf(Mine);
        Assert.Equal(2, Seen(cosmos).Count);
        Assert.All(Grid(cosmos), p => Assert.Null(cosmos.PcAt(p)));
    });

    [Fact]
    public void Double_clicking_a_ring_asks_for_that_pc_and_a_drive_opens_straight_away() => Sta.Run(() =>
    {
        var cosmos = CosmosOf(Everyone);
        var (pcs, opened, picked) = (new List<string>(), new List<string?>(), new List<string?>());
        cosmos.PcOpened += pcs.Add;
        cosmos.Opened += s => opened.Add(s.Path);
        cosmos.Picked += s => picked.Add(s?.Path);
        var empty = Grid(cosmos).Last(p => cosmos.PcAt(p) == "attic-pc" && cosmos.At(p) is null);

        cosmos.Press(empty, 1);
        Assert.Empty(pcs);
        cosmos.Press(empty, 2);
        Assert.Equal(["attic-pc"], pcs);
        cosmos.Press(Seen(cosmos)[AtticData][0], 2);
        Assert.Equal([AtticData], opened);
        Assert.Equal([null], picked);
    });

    [Fact]
    public void Scrolling_goes_all_pcs_then_one_then_a_drive_and_back_out() => Sta.Run(() =>
    {
        var cosmos = CosmosOf(Everyone);
        var (pcs, opened, left) = (new List<string>(), new List<string?>(), 0);
        cosmos.PcOpened += pc => { pcs.Add(pc); cosmos.GoTo(pc); };
        cosmos.LeftPc += () => { left++; cosmos.GoTo(null); };
        cosmos.Opened += s => opened.Add(s.Path);

        var at = Seen(cosmos)[AtticData][0];
        for (var i = 0; i < 12 && pcs.Count == 0; i++) cosmos.Zoom(at, 120);
        Assert.Equal(["attic-pc"], pcs);
        Assert.Empty(opened);
        cosmos.UpdateLayout();
        Assert.Equal([Attic, AtticData], Seen(cosmos).Keys.Order());

        for (var i = 0; i < 12 && left == 0; i++) cosmos.Zoom(new(500, 380), -120);
        Assert.Equal(1, left);
        Assert.Equal(5, Seen(cosmos).Count);

        cosmos.GoTo("attic-pc");
        at = Seen(cosmos)[AtticData][0];
        for (var i = 0; i < 12 && opened.Count == 0; i++) cosmos.Zoom(at, 120);
        Assert.Equal([AtticData], opened);
    });

    [Theory]
    [InlineData(2, 1, 1000, 760)]
    [InlineData(8, 2, 1000, 760)]
    [InlineData(8, 8, 1000, 760)]
    [InlineData(4, 2, 560, 420)]
    [InlineData(4, 2, 120, 90)]
    public void Draws_any_number_of_pcs_at_any_size(int pcs, int each, double width, double height) => Sta.Run(() =>
    {
        var drives = Enumerable.Range(0, pcs).SelectMany(p => Enumerable.Range(0, each).Select(d => new DriveLook(p == 0 ? $@"{(char)('C' + d)}:\" : $@"\\pc-{p}\:{(d == 0 ? "" : $"disk{d}")}", "", (d + p + 1) * TB / 4, TB / 9))).ToArray();
        var cosmos = CosmosOf(drives, new(width, height));
        if (width < 500) return;
        var middles = Seen(cosmos);
        Assert.Equal(pcs * each, middles.Count);
        Assert.Equal(pcs, Grid(cosmos).Select(cosmos.PcAt).OfType<string>().Distinct().Count());
    });

    [Fact]
    public void Explore_steps_out_through_the_pc_and_back_again() => Sta.Run(() =>
    {
        var map = MapOf(Everyone);
        map.ShowAllDrives();
        Assert.Equal(["This PC", "attic-pc", "shed-pc"], Chips(map));
        Assert.Equal(["This PC", "This PC", "attic-pc", "attic-pc", "shed-pc"], Rows(map).Select(r => r.Group));
        Assert.Equal("All PCs", map.AllDrivesButton.Content);
        Assert.False(map.UpButton.IsEnabled);

        map.ShowPc("attic-pc");
        Assert.Equal("attic-pc", map.CurrentPc);
        Assert.Equal(["Main drive", "/data"], Chips(map));
        Assert.Equal(["Main drive", "/data"], Rows(map).Select(r => r.Spot.Name));
        Assert.Equal(["attic-pc"], Trail(map));

        map.Use(Check(AtticData));
        map.GoToAsync(AtticData).GetAwaiter().GetResult();
        Assert.False(map.IsShowingDrives);
        Assert.Equal(["attic-pc", "/data"], Trail(map));
        Assert.Equal(["Main drive", "/data"], Chips(map));

        // Backspace goes to the PC first, then to all of them, and stops there.
        Press(map, System.Windows.Input.Key.Back);
        Assert.Equal("attic-pc", map.CurrentPc);
        Press(map, System.Windows.Input.Key.Back);
        Assert.True(map is { IsShowingDrives: true, CurrentPc: null });
        Press(map, System.Windows.Input.Key.Back);
        Assert.True(map is { IsShowingDrives: true, CurrentPc: null });

        // Back retraces the same steps.
        map.HandleKey(System.Windows.Input.Key.Left, System.Windows.Input.ModifierKeys.Alt);
        Assert.Equal("attic-pc", map.CurrentPc);
        map.HandleKey(System.Windows.Input.Key.Left, System.Windows.Input.ModifierKeys.Alt);
        Assert.False(map.IsShowingDrives);
        map.HandleKey(System.Windows.Input.Key.Right, System.Windows.Input.ModifierKeys.Alt);
        Assert.Equal("attic-pc", map.CurrentPc);
    });

    [Fact]
    public void Explore_with_only_this_pc_never_mentions_pcs() => Sta.Run(() =>
    {
        var map = MapOf(Mine);
        map.Use(Check(@"C:\"));
        map.GoToAsync(@"C:\").GetAwaiter().GetResult();
        Assert.Equal([@"C:\"], Trail(map));
        Press(map, System.Windows.Input.Key.Back);
        Assert.True(map is { IsShowingDrives: true, CurrentPc: null });
        Assert.Equal("Your drives", map.AllDrivesButton.Content);
        Assert.Equal(["Drive C", "Drive D"], Chips(map));
        Assert.All(Rows(map), r => Assert.Equal("", r.Group));
    });

    [Fact]
    public void Explore_comes_out_when_the_pc_you_are_in_goes() => Sta.Run(() =>
    {
        var looks = Everyone;
        var map = MapOf(Everyone);
        map.LookAtDrives = _ => looks;
        map.ShowPc("shed-pc");
        looks = [.. Everyone.Where(d => d.Root != Shed)];
        map.ShowChips();
        Assert.True(map is { IsShowingDrives: true, CurrentPc: null });
        Assert.Equal(["This PC", "attic-pc"], Chips(map));

        looks = Mine;
        map.ShowChips();
        Assert.Equal(["Drive C", "Drive D"], Chips(map));
        Assert.All(Rows(map), r => Assert.Equal("", r.Group));
    });

    private static MapView MapOf(DriveLook[] looks)
    {
        var map = new MapView { IsLive = false, LookAtDrives = _ => looks };
        map.ShowChips();
        return map;
    }

    private static Snapshot Check(string root) => new(root, DateTimeOffset.Now, 10, 5, new() { [root] = 5, [Path.Combine(root, "films")] = 4 });

    private static void Press(MapView map, System.Windows.Input.Key key) => map.HandleKey(key, System.Windows.Input.ModifierKeys.None);

    private static IEnumerable<string> Chips(MapView map) => map.DriveChips.Items.OfType<DriveChip>().Select(c => c.Name);

    private static IEnumerable<string> Trail(MapView map) => map.Crumbs.Items.OfType<Crumb>().Select(c => c.Name);

    private static List<FolderRow> Rows(MapView map) => [.. map.List.Items.OfType<FolderRow>()];

    private static CosmosView CosmosOf(DriveLook[] drives, Size? size = null)
    {
        var cosmos = new CosmosView();
        cosmos.Show([.. drives.Select(d => (new Spot(Words.Short(d.Root), d.Used, d.UsedPercent, 200, new FolderNode(d.Root, null)) { Where = "Some free", IsAway = d.IsAway }, d.Total))]);
        var room = size ?? new(1000, 760);
        cosmos.Measure(room);
        cosmos.Arrange(new Rect(room));
        cosmos.UpdateLayout();
        return cosmos;
    }

    private static IEnumerable<Point> Grid(CosmosView cosmos)
    {
        for (var x = 2.0; x < cosmos.ActualWidth; x += 6)
            for (var y = 2.0; y < cosmos.ActualHeight; y += 6) yield return new(x, y);
    }

    private static Dictionary<string, List<Point>> Seen(CosmosView cosmos) =>
        Grid(cosmos).Select(p => (Point: p, cosmos.At(p)?.Path)).Where(p => p.Path is not null).GroupBy(p => p.Path!).ToDictionary(g => g.Key, g => g.Select(p => p.Point).ToList());
}
