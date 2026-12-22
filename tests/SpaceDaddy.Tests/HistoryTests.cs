using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class HistoryTests
{
    private const long GB = 1024L * 1024 * 1024;
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 3, 45, 0, TimeSpan.Zero);

    private static Snapshot Snap(double daysAgo, long freeGb) => new(@"C:\", Now.AddDays(-daysAgo), 1800 * GB, freeGb * GB, new() { [@"C:\"] = 9 * GB }, new() { [@"C:\a.bin"] = GB });

    [Fact]
    public void Headlines_match_the_checks_and_skip_broken_files()
    {
        using var temp = new TempFolder();
        var store = new SnapshotStore(temp.Path);
        store.Save(Snap(2, 400));
        store.Save(Snap(1, 380));
        temp.File(@"C\20260101-000000.json.gz", 3);
        temp.File(@"C\20990101-000000.json.gz", 0);

        Assert.Equal([new(Now.AddDays(-2), 1800 * GB, 400 * GB), new(Now.AddDays(-1), 1800 * GB, 380 * GB)], store.Readings(@"C:\"));
        Assert.Equal(380 * GB, store.Newest(@"C:\")?.FreeBytes);
        Assert.Empty(Directory.GetFiles(Path.Combine(temp.Path, "C"), "*.new"));
    }

    [Theory]
    [InlineData(0.8, 1)]
    [InlineData(6.8, 7)]
    [InlineData(29.8, 12)]
    public void Compares_with_the_check_nearest_to_that_long_ago(double days, double expected)
    {
        using var temp = new TempFolder();
        var store = new SnapshotStore(temp.Path);
        foreach (var ago in new[] { 12, 8, 7, 1, 0.1, 0 }) store.Save(Snap(ago, 400));

        Assert.Equal(Now.AddDays(-expected), store.Before(@"C:\", TimeSpan.FromDays(days))?.TakenAt);
    }

    [Fact]
    public void One_check_has_nothing_to_compare_with()
    {
        using var temp = new TempFolder();
        var store = new SnapshotStore(temp.Path);
        Assert.Null(store.Before(@"C:\", TimeSpan.FromDays(1)));
        store.Save(Snap(0, 400));
        Assert.Null(store.Before(@"C:\", TimeSpan.FromDays(1)));
    }

    [Fact]
    public void You_choose_what_counts_as_low()
    {
        Assert.Equal(Mood.Fine, Forecast.For(1800 * GB, 170 * GB, Now, []).Mood);
        Assert.Equal(Mood.Watch, Forecast.For(1800 * GB, 170 * GB, Now, [], 100).Mood);
        Assert.Equal(Mood.Act, Forecast.For(1800 * GB, 90 * GB, Now, [], 100).Mood);
        // A tenth of a small drive, whatever the number says.
        Assert.Equal(Mood.Watch, Forecast.For(200 * GB, 30 * GB, Now, [], 100).Mood);
    }

    [Theory]
    [InlineData(118, 200)]
    [InlineData(200, 200)]
    [InlineData(0, 1)]
    [InlineData(999, 1000)]
    [InlineData(1500, 2048)]
    [InlineData(29000, 40960)]
    public void Chart_lines_land_on_round_numbers(long gb, long expected) => Assert.Equal(expected * GB, HistoryChart.Ceiling(gb * GB));

    [Fact]
    public void Chart_finds_the_nearest_check_and_says_what_changed() => Sta.Run(() =>
    {
        Reading[] readings = [new(Now.AddDays(-10), 1800 * GB, 400 * GB), new(Now.AddDays(-9), 1800 * GB, 390 * GB), new(Now, 1800 * GB, 340 * GB)];
        var chart = new HistoryChart { Readings = readings };
        chart.Measure(new(600, 180));
        chart.Arrange(new(0, 0, 600, 180));

        Assert.Equal(0, chart.NearestTo(0));
        Assert.Equal(1, chart.NearestTo(130));
        Assert.Equal(2, chart.NearestTo(590));
        Assert.StartsWith("60 GB less free space than", HistoryChart.Describe(readings));
        Assert.Contains("fills in", HistoryChart.Describe([readings[0]]));
        Assert.Null(new HistoryChart().NearestTo(5));
    });
}

public class KindTests
{
    [Theory]
    [InlineData("Holiday.MP4", "Video")]
    [InlineData("setup.old.zip", "Zips and installers")]
    [InlineData("docker_data.vhdx", "Disk images")]
    [InlineData("README", Kinds.Other)]
    [InlineData("odd.", Kinds.Other)]
    [InlineData("thing.zzz", Kinds.Other)]
    public void Goes_by_the_end_of_the_name(string name, string expected) => Assert.Equal(expected, Kinds.Of(name));

    [Fact]
    public async Task A_scan_adds_up_every_kind_and_a_saved_check_keeps_it()
    {
        using var temp = new TempFolder();
        temp.File("a.mp4", 100);
        temp.File(@"deep\er\b.mkv", 50);
        temp.File(@"deep\c.pdf", 7);
        temp.File(@"deep\d", 3);
        var root = await Scanner.ScanAsync(temp.Path);

        var kinds = Snapshot.From(root, 1, 1, DateTimeOffset.Now).Kinds;

        Assert.NotNull(kinds);
        Assert.Equal(150, kinds["Video"]);
        Assert.Equal(7, kinds["Documents"]);
        Assert.Equal(3, kinds[Kinds.Other]);
        Assert.Equal(root.TotalBytes, kinds.Values.Sum());
    }
}

public class LooseFileTests
{
    private static readonly DateTime Now = new(2026, 12, 22);

    private static KeepRule Rule(TempFolder temp, string match = "*") => new("Old", temp.Path, match, 7, ["keep.zip"], true);

    [Fact]
    public void Files_are_only_offered_when_the_rule_asks_for_them()
    {
        using var temp = new TempFolder();
        temp.File("old.zip", 100, Now.AddDays(-20));
        temp.File("keep.zip", 100, Now.AddDays(-20));
        temp.File("new.zip", 100, Now.AddDays(-2));
        temp.File(@"folder\a.bin", 5, Now.AddDays(-20));

        Assert.Equal(["old.zip", "folder"], RuleFinder.Find([Rule(temp)], Now).Select(f => Path.GetFileName(f.Path)));
        Assert.Equal("folder", Path.GetFileName(Assert.Single(RuleFinder.Find([Rule(temp) with { LooseFiles = false }], Now)).Path));
        Assert.Equal("1 folder and 1 file", Words.Count(RuleFinder.Find([Rule(temp)], Now)));
        Assert.Equal("1 file", Words.Count(RuleFinder.Find([Rule(temp, "*.zip")], Now)));
    }

    [Fact]
    public void A_download_counts_from_when_it_arrived()
    {
        using var temp = new TempFolder();
        temp.File("a.zip", 100, Now.AddDays(-900));
        File.SetCreationTime(Path.Combine(temp.Path, "a.zip"), Now.AddDays(-1));

        Assert.Empty(RuleFinder.Find([Rule(temp)], Now));
    }

    [Theory]
    [InlineData(FileAttributes.Hidden)]
    [InlineData(FileAttributes.System)]
    [InlineData(FileAttributes.Offline)]
    public void Hidden_and_online_only_files_are_left_alone(FileAttributes attributes)
    {
        using var temp = new TempFolder();
        temp.File("a.zip", 100, Now.AddDays(-20));
        File.SetAttributes(Path.Combine(temp.Path, "a.zip"), attributes);

        Assert.Empty(RuleFinder.Find([Rule(temp)], Now));
    }

    [Fact]
    public void A_file_is_checked_again_before_it_moves()
    {
        using var temp = new TempFolder();
        temp.File("a.zip", 100, Now.AddDays(-20));
        var item = Assert.Single(RuleFinder.Find([Rule(temp)], Now));
        Assert.True(RuleFinder.StillClearable(item, [Rule(temp)], Now));
        Assert.False(RuleFinder.StillClearable(item, [Rule(temp) with { LooseFiles = false }], Now));

        temp.File("a.zip", 200, Now);
        Assert.False(RuleFinder.StillClearable(item, [Rule(temp)], Now));
    }

    [Fact]
    public void Loose_files_in_a_drive_or_user_folder_are_never_offered()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var folder in new[] { @"C:\", home })
        {
            Assert.NotNull(new KeepRule("x", folder, "boot*", 7, null, true).Problem());
            Assert.Null(new KeepRule("x", folder, "boot*", 7).Problem());
        }
        Assert.Null(new KeepRule("x", Path.Combine(home, "Downloads"), "*", 7, null, true).Problem());
    }
}
