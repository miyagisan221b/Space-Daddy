using System.Windows;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class GalaxyTests
{
    private static FolderNode Drive() => new Snapshot(@"C:\", DateTimeOffset.Now, 1, 1, new()
    {
        [@"C:\"] = 2600, [@"C:\Code"] = 800, [@"C:\Code\Big"] = 500, [@"C:\Code\Small"] = 200, [@"C:\Leaf"] = 700, [@"C:\Tiny"] = 1,
        [@"C:\Steam"] = 1000, [@"C:\Steam\apps"] = 995, [@"C:\Steam\apps\common"] = 994, [@"C:\Steam\apps\common\One"] = 600, [@"C:\Steam\apps\common\Two"] = 390,
    }).ToTree();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(150)]
    public void Worlds_fit_never_touch_and_match_their_sizes(int count)
    {
        var random = new Random(count);
        long[] sizes = [.. Enumerable.Range(0, count).Select(_ => (long)(1e6 * Math.Pow(random.NextDouble(), 4)) + 1000).OrderDescending()];
        var circles = SpiralLayout.Arrange(sizes, 1);

        Assert.Equal(count, circles.Length);
        Assert.All(circles, c => Assert.True(Math.Sqrt(c.X * c.X + c.Y * c.Y) + c.R <= 1.0001));
        for (var i = 0; i < count; i++)
            for (var j = 0; j < i; j++)
                Assert.True(Math.Sqrt(Math.Pow(circles[i].X - circles[j].X, 2) + Math.Pow(circles[i].Y - circles[j].Y, 2)) > circles[i].R + circles[j].R);
        if (count > 1) Assert.Equal((double)sizes[1] / sizes[0], Math.Pow(circles[1].R / circles[0].R, 2), 3);
    }

    [Fact]
    public void Wrapper_folders_are_skipped()
    {
        var games = Drive().Nearest(@"C:\Steam\apps\common");
        Assert.Equal(@"C:\Steam", games.Outer.Path);
        Assert.Equal(@"C:\Steam\apps\common", games.Outer.Contents.Path);
        Assert.Equal(@"C:\Steam", games.Children[0].Above?.Path);
        Assert.Equal(@"C:\", games.Above?.Path);
        Assert.Null(games.Above?.Above);
    }

    [Fact]
    public void What_is_in_a_drive_sits_in_the_middle()
    {
        var bodies = StarSystem.Of(Drive()).Bodies;

        Assert.True(bodies.Length > 1);
        Assert.Equal(0, bodies.Min(b => b.X - b.R) + bodies.Max(b => b.X + b.R), 6);
        // A little low, so the top one's name fits above it.
        Assert.InRange(bodies.Min(b => b.Y - b.R), -0.88, 0);
        Assert.InRange(bodies.Max(b => b.Y + b.R), 0, 0.98);
    }

    [Fact]
    public void Click_picks_and_double_click_opens() => Sta.Run(() =>
    {
        var galaxy = GalaxyOf(Drive(), new Size(900, 700));
        var seen = Seen(galaxy);
        Assert.Contains(@"C:\Leaf", seen.Keys);
        Assert.Contains(@"C:\Steam\apps\common\One", seen.Keys);
        Assert.DoesNotContain(@"C:\Steam\apps", seen.Keys);
        Assert.DoesNotContain(@"C:\Steam\apps\common", seen.Keys);

        var opened = new List<string?>();
        galaxy.Opened += s => opened.Add(s.Path);
        galaxy.Press(seen[@"C:\Leaf"], 2);
        Assert.Equal([@"C:\Leaf"], opened);
    });

    [Fact]
    public void Zooming_in_and_out_changes_which_folder_you_are_in() => Sta.Run(() =>
    {
        var galaxy = GalaxyOf(Drive(), new Size(900, 700));
        var arrived = new List<string>();
        galaxy.Arrived += f => arrived.Add(f.Path);
        var steam = Seen(galaxy).Where(s => s.Key.StartsWith(@"C:\Steam")).Select(s => s.Value).First();

        for (var i = 0; i < 12 && arrived.Count == 0; i++) Zoom(galaxy, steam, 120);
        Assert.Equal([@"C:\Steam"], arrived);
        for (var i = 0; i < 12 && arrived.Count == 1; i++) Zoom(galaxy, new(450, 350), -120);
        Assert.Equal([@"C:\Steam", @"C:\"], arrived);
        // Above a drive is the rest of your drives. The drive is whole again when you come back.
        var left = 0;
        galaxy.LeftDrive += () => left++;
        for (var i = 0; i < 12 && left == 0; i++) Zoom(galaxy, new(450, 350), -120);
        Assert.Equal(1, left);
        Assert.Equal(2, arrived.Count);
        galaxy.UpdateLayout();
        Assert.Contains(@"C:\Leaf", Seen(galaxy).Keys);
    });

    [Fact]
    public void Can_fly_between_any_two_folders() => Sta.Run(() =>
    {
        var drive = Drive();
        var galaxy = GalaxyOf(drive, new Size(900, 700));
        galaxy.GoTo(drive.Nearest(@"C:\Steam"));
        galaxy.UpdateLayout();
        Assert.Contains(@"C:\Steam\apps\common\Two", Seen(galaxy).Keys);
        galaxy.GoTo(drive.Nearest(@"C:\Code"));
        galaxy.UpdateLayout();
        var seen = Seen(galaxy);
        Assert.Contains(@"C:\Code\Big", seen.Keys);
        Assert.Contains(@"C:\Code\Small", seen.Keys);
    });

    [Fact]
    public void Hiding_the_galaxy_and_bringing_it_back_keeps_your_place() => Sta.Run(() =>
    {
        var drive = Drive();
        var galaxy = GalaxyOf(drive, new Size(1300, 700));
        galaxy.Covered = new(400, 0, 0, 0);
        galaxy.GoTo(drive.Nearest(@"C:\Steam"));
        galaxy.UpdateLayout();
        var before = Seen(galaxy);

        // What switching to the list and back does: the panel takes the whole width while the galaxy is gone.
        galaxy.Visibility = Visibility.Collapsed;
        galaxy.Covered = new(1300, 0, 0, 0);
        galaxy.Arrange(new Rect(0, 0, 0, 700));
        galaxy.UpdateLayout();
        galaxy.Visibility = Visibility.Visible;
        galaxy.Measure(new Size(1300, 700));
        galaxy.Arrange(new Rect(0, 0, 1300, 700));
        galaxy.UpdateLayout();
        galaxy.Covered = new(400, 0, 0, 0);
        galaxy.UpdateLayout();

        Assert.Equal(before, Seen(galaxy));
    });

    [Fact]
    public void Draws_at_any_size_without_crashing() => Sta.Run(() =>
    {
        foreach (var size in new[] { new Size(1600, 900), new Size(40, 30), new Size(5, 5), new Size(0, 0) }) GalaxyOf(Drive(), size);
    });

    [Fact]
    public void The_sky_can_be_created() => Sta.Run(() => new StarField().UpdateLayout());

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

    private static void Zoom(GalaxyView galaxy, Point at, int delta)
    {
        galaxy.Zoom(at, delta);
        galaxy.UpdateLayout();
    }

    /// <summary>Clicks all over and notes what each spot picks.</summary>
    private static Dictionary<string, Point> Seen(GalaxyView galaxy)
    {
        var seen = new Dictionary<string, Point>();
        var at = new Point();
        void Note(Spot? s)
        {
            if (s?.Path is { } path) seen[path] = at;
        }
        galaxy.Picked += Note;
        for (at.X = 2; at.X < galaxy.ActualWidth; at.X += 6)
            for (at.Y = 2; at.Y < galaxy.ActualHeight; at.Y += 6)
                galaxy.Press(at, 1);
        galaxy.Picked -= Note;
        return seen;
    }

    private static GalaxyView GalaxyOf(FolderNode folder, Size size)
    {
        var galaxy = new GalaxyView();
        galaxy.GoTo(folder);
        galaxy.Measure(size);
        galaxy.Arrange(new Rect(size));
        // WPF only reports the new size, and draws for it, once layout has finished.
        galaxy.UpdateLayout();
        return galaxy;
    }
}
