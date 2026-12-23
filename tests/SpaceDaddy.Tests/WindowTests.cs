using System.Windows;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class PlaceTests
{
    private static readonly Rect Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void Comes_back_as_it_was()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "window.json");
        var place = new Place(-1200, 40, 1100, 800, true, "Galaxy", @"C:\Code");
        Assert.Null(Place.Load(file));

        place.Save(file);

        Assert.Equal(place, Place.Load(file));
    }

    [Theory]
    [InlineData(2500, 100, 1000, 700, 920, 100)]
    [InlineData(-3000, -3000, 1000, 700, 0, 0)]
    [InlineData(100, 100, 5000, 5000, 0, 0)]
    [InlineData(100, 100, 1000, 700, 100, 100)]
    public void Always_lands_on_a_screen(double left, double top, double width, double height, double expectedLeft, double expectedTop)
    {
        var spot = new Place(left, top, width, height, false, null, null).Within(Screen);

        Assert.Equal(new Point(expectedLeft, expectedTop), spot.TopLeft);
        Assert.True(Screen.Contains(spot));
    }
}

public class DriveTests
{
    [Theory]
    [InlineData("c", @"C:\")]
    [InlineData(" f: ", @"F:\")]
    [InlineData("F:/", @"F:\")]
    [InlineData(@"F:\", @"F:\")]
    [InlineData(@"F:\Stuff", null)]
    [InlineData("Media", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Understands_what_people_type(string? typed, string? expected) => Assert.Equal(expected, Drives.Tidied(typed));

    [Fact]
    public void Drives_can_be_added_and_removed()
    {
        var settings = new Settings([@"C:\", @"V:\"], [], 80, 5, false);

        var more = settings.WithDrive(@"F:\", true).WithDrive(@"f:\", true);

        Assert.Equal([@"C:\", @"f:\", @"V:\"], more.Drives);
        Assert.Equal([@"C:\", @"V:\"], more.WithDrive(@"F:\", false).Drives);
        Assert.Equal((80, 5, false), (more.LowGB, more.GrewGB, more.Notify));
    }

    [Fact]
    public void Old_settings_files_get_the_usual_numbers_and_nonsense_is_put_right()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(file, """{ "Drives": ["c", "C:\\", "nope", null], "Rules": [] }""");
        var old = Settings.Load(file);
        Assert.Equal([@"C:\"], old.Drives);
        Assert.Equal((60, 20, true), (old.LowGB, old.GrewGB, old.Notify));

        File.WriteAllText(file, """{ "LowGB": -4, "GrewGB": 0 }""");
        var odd = Settings.Load(file);
        Assert.Empty(odd.Drives);
        Assert.Equal((1, 1), (odd.LowGB, odd.GrewGB));
    }

    [Fact]
    public void A_watched_drive_that_is_missing_still_shows_so_it_can_be_removed()
    {
        var free = Enumerable.Range('D', 23).Select(c => $@"{(char)c}:\").First(d => !new DriveInfo(d).IsReady);
        var drives = Drives.All([free]);

        Assert.False(Assert.Single(drives, d => d.Root == free).IsHere);
        Assert.Contains(drives, d => d.Root == Path.GetPathRoot(Environment.SystemDirectory) && !d.IsOn);
    }

    [Fact]
    public void Opens_where_you_left_off_if_that_drive_is_still_here()
    {
        Assert.Equal(@"D:\Film", MapView.FirstToShow([@"C:\", @"D:\"], @"D:\Film"));
        Assert.Equal(@"C:\", MapView.FirstToShow([@"C:\"], @"D:\Film"));
        Assert.Equal(@"C:\", MapView.FirstToShow([@"C:\"], null));
        Assert.Null(MapView.FirstToShow([], @"D:\Film"));
    }
}

public class OneWindowTests
{
    [Fact]
    public void A_second_copy_rings_the_first_and_steps_aside()
    {
        var home = $@"C:\Test\{Guid.NewGuid()}";
        using var opened = new BlockingRings();
        using (var first = Doorbell.Answer(home, false, opened.Add))
        {
            Assert.NotNull(first);
            Assert.Null(Doorbell.Answer(home, false, _ => { }));
            Assert.False(opened.Take());
            Assert.Null(Doorbell.Answer(home.ToUpperInvariant(), true, _ => { }));
            Assert.True(opened.Take());
        }
        using var again = Doorbell.Answer(home, false, _ => { });
        Assert.NotNull(again);
    }

    [Fact]
    public void Knows_its_own_notification()
    {
        Assert.True(NightWatch.IsFromNotification(["SpaceDaddy:overview"]));
        Assert.False(NightWatch.IsFromNotification([]));
        Assert.False(NightWatch.IsFromNotification(["--watch"]));
    }

    private sealed class BlockingRings : IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<bool> _rings = [];

        public void Add(bool overview) => _rings.Add(overview);

        public bool Take() => _rings.TryTake(out var ring, TimeSpan.FromSeconds(5)) ? ring : throw new TimeoutException("Nobody rang.");

        public void Dispose() => _rings.Dispose();
    }
}

public class TroubleTests
{
    [Fact]
    public void Says_when_the_disk_is_full()
    {
        Assert.Contains("too full", Trouble.Describe(new IOException("x", unchecked((int)0x80070070))));
        Assert.DoesNotContain("too full", Trouble.Describe(new IOException("x")));
    }

    [Fact]
    public void Gives_up_only_when_problems_come_in_a_rush()
    {
        var start = new DateTime(2026, 12, 23);
        var slow = new ProblemCounter(3, TimeSpan.FromSeconds(10));
        Assert.All(Enumerable.Range(0, 20), i => Assert.False(slow.IsTooMany(start.AddSeconds(5 * i))));

        var fast = new ProblemCounter(3, TimeSpan.FromSeconds(10));
        Assert.Equal([false, false, false, true], Enumerable.Range(0, 4).Select(i => fast.IsTooMany(start.AddSeconds(i))));
    }
}

public class ScanRowTests
{
    [Fact]
    public void Never_goes_backwards_or_claims_to_be_done()
    {
        var row = new ScanRow(@"Q:\", "Reading Q:", 200);
        row.Report(new(100, 1));
        row.Report(new(80, 1));
        Assert.Equal("Reading Q:  50%", row.Text);
        row.Report(new(500, 1));
        Assert.Equal("Reading Q:  99%", row.Text);
    }

    [Fact]
    public void Counts_files_when_nobody_knows_how_many_there_are()
    {
        var row = new ScanRow(@"Q:\", "Reading Q:", 0);
        row.Report(new(1234, 1));
        Assert.False(row.HasPercent);
        Assert.Equal($"Reading Q:  {1234:N0} files so far", row.Text);
    }

    [Fact]
    public void Stops_only_its_own_drive()
    {
        var one = new ScanRow(@"Q:\", "Reading Q:", 0);
        var other = new ScanRow(@"R:\", "Reading R:", 0);
        one.Stop();
        Assert.True(one.Stopped.IsCancellationRequested);
        Assert.False(other.Stopped.IsCancellationRequested);
    }
}

public class PickingSeveralTests
{
    private const long GB = 1024L * 1024 * 1024;

    private static FolderNode Tree() => new Snapshot(@"Q:\", DateTimeOffset.Now, 1, 1, new() { [@"Q:\"] = 30 * GB, [@"Q:\Code"] = 20 * GB, [@"Q:\Code\Game"] = 8 * GB, [@"Q:\Codex"] = 5 * GB },
        new() { [@"Q:\Code\Game\a.mp4"] = 2 * GB, [@"Q:\Code\b.zip"] = GB }).ToTree();

    [Fact]
    public void Things_inside_other_picked_things_are_not_counted_twice()
    {
        var tree = Tree();
        var code = tree.Nearest(@"Q:\Code");
        var game = tree.Nearest(@"Q:\Code\Game");
        Spot[] picked = [Spot.For(game, 1), Spot.For(game, game.BigFiles[0], 1), Spot.For(code, 1), Spot.For(tree.Nearest(@"Q:\Codex"), 1), new("Smaller things", 9, 1, 0)];

        Assert.Equal([@"Q:\Code", @"Q:\Codex"], Spot.Outermost(picked).Select(s => s.Path));
        Assert.Equal([@"Q:\Code\Game\a.mp4", @"Q:\Code\b.zip"], Spot.Outermost([Spot.For(game, game.BigFiles[0], 1), Spot.For(code, code.BigFiles[0], 1)]).Select(s => s.Path));
    }

    // Rescanning used to lose what was picked when it was further down the folder list.
    [Fact]
    public void Finds_a_folder_or_file_again_wherever_it_is()
    {
        var tree = Tree();
        Assert.Equal(8 * GB, Spot.At(tree, @"q:\code\game")?.Bytes);
        Assert.Equal(2 * GB, Spot.At(tree, @"Q:\Code\Game\a.mp4")?.Bytes);
        Assert.Null(Spot.At(tree, @"Q:\Code\Gone"));
        Assert.Null(Spot.At(tree, @"Q:\Code\Game\gone.mp4"));
    }

    [Fact]
    public void Asks_about_one_thing_or_many_in_plain_words()
    {
        var tree = Tree();
        var code = Spot.For(tree.Nearest(@"Q:\Code"), 1);
        var one = MapView.AskToMove([code]);
        Assert.Equal("Move Code to the Recycle Bin?", one.Title);
        Assert.Contains(@"20 GB in Q:\", one.Detail);

        var many = MapView.AskToMove([.. Enumerable.Repeat(code, 8)]);
        Assert.Contains("8 things (160 GB)", many.Title);
        Assert.Contains("and 2 more", many.Detail);
    }
}
