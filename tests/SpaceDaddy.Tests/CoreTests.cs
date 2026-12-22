using System.Diagnostics;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("space-").FullName;

    public void File(string relative, int bytes, DateTime? touched = null)
    {
        var file = System.IO.Path.Combine(Path, relative);
        var parent = System.IO.Path.GetDirectoryName(file) ?? Path;
        Directory.CreateDirectory(parent);
        System.IO.File.WriteAllBytes(file, new byte[bytes]);
        if (touched is not { } when) return;

        System.IO.File.SetCreationTime(file, when);
        System.IO.File.SetLastWriteTime(file, when);
        Directory.SetLastWriteTime(parent, when);
    }

    public void Dispose() => Directory.Delete(Path, true);
}

public class ScannerTests
{
    [Fact]
    public async Task Adds_up_every_level()
    {
        using var temp = new TempFolder();
        temp.File("a.bin", 10);
        temp.File(@"one\b.bin", 20);
        temp.File(@"one\two\c.bin", 30);

        var root = await Scanner.ScanAsync(temp.Path);

        Assert.Equal(60, root.TotalBytes);
        Assert.Equal(3, root.FileCount);
        Assert.Equal(3, Snapshot.From(root, 1, 1, DateTimeOffset.Now).FileCount);
        Assert.Equal(50, Assert.Single(root.Children).TotalBytes);
    }

    [Fact]
    public async Task Does_not_follow_junctions()
    {
        using var temp = new TempFolder();
        using var outside = new TempFolder();
        outside.File("big.bin", 5000);
        temp.File("small.bin", 5);
        var link = Path.Combine(temp.Path, "link");
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside.Path}\"") { CreateNoWindow = true });
        Assert.NotNull(mklink);
        await mklink.WaitForExitAsync();
        Assert.True(File.Exists(Path.Combine(link, "big.bin")));

        var root = await Scanner.ScanAsync(temp.Path);
        Directory.Delete(link);

        Assert.Equal(5, root.TotalBytes);
    }

    [Theory]
    [InlineData("dot.")]
    [InlineData("space ")]
    [InlineData(" ")]
    public async Task Is_not_trapped_by_names_Windows_would_trim(string name)
    {
        using var temp = new TempFolder();
        temp.File("a.bin", 10);
        var odd = @"\\?\" + Path.Join(temp.Path, name);
        Directory.CreateDirectory(odd);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var root = await Scanner.ScanAsync(temp.Path, cancel: stop.Token);
        Directory.Delete(odd);

        Assert.Equal(10, root.TotalBytes);
    }

    [Fact]
    public async Task Names_big_files_and_keeps_totals_right_when_things_change()
    {
        const int big = 21 * 1024 * 1024;
        using var temp = new TempFolder();
        temp.File(@"one\film.mkv", big);
        temp.File(@"one\note.txt", 10);
        temp.File(@"two\film.mkv", big);

        var root = await Scanner.ScanAsync(temp.Path);
        var one = root.Nearest(Path.Join(temp.Path, @"one\not\there"));
        Assert.Equal("one", one.Name);
        Assert.Equal(big, Assert.Single(one.BigFiles).Bytes);

        one.Remove(one.BigFiles[0]);
        Assert.Equal(big + 10, root.TotalBytes);

        root.Remove(root.Nearest(Path.Join(temp.Path, "two")));
        Assert.Equal(10, root.TotalBytes);

        temp.File(@"one\deeper\new.bin", 500);
        one.Update(await Scanner.ScanAsync(one.Path));
        Assert.Equal(big + 510, root.TotalBytes);
        Assert.Equal(Path.Join(temp.Path, @"one\deeper"), Assert.Single(one.Children).Path);
    }

    [Fact]
    public void A_drive_root_keeps_its_slash() =>
        Assert.Equal(@"C:\Code", new FolderNode("Code", new FolderNode(@"C:\", null)).Path);
}

public class GrowthTests
{
    private const long GB = 1024L * 1024 * 1024;
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 3, 30, 0, TimeSpan.Zero);

    private static Reading Then(double daysAgo, long freeGb) => new(Now.AddDays(-daysAgo), 1800 * GB, freeGb * GB);

    private static Snapshot Snap(double daysAgo, long freeGb, params (string Path, long Gb)[] folders) =>
        new(@"C:\", Now.AddDays(-daysAgo), 1800 * GB, freeGb * GB, folders.ToDictionary(f => f.Path, f => f.Gb * GB, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void Names_the_deepest_folder_that_explains_it()
    {
        var before = Snap(1, 400, (@"C:\", 100), (@"C:\Code", 50), (@"C:\Code\Game", 20), (@"C:\Code\Game\Logs", 5));
        var after = Snap(0, 380, (@"C:\", 120), (@"C:\Code", 70), (@"C:\Code\Game", 40), (@"C:\Code\Game\Logs", 24));

        var change = Assert.Single(Growth.Grew(before, after));

        Assert.Equal(@"C:\Code\Game\Logs", change.Path);
        Assert.Equal("Game › Logs", change.Label);
        Assert.Equal(19 * GB, change.Bytes);
    }

    [Fact]
    public void Growth_is_not_hidden_by_something_else_shrinking()
    {
        var before = Snap(1, 400, (@"C:\", 100), (@"C:\Code", 90), (@"C:\Code\A", 50), (@"C:\Code\B", 40));
        var after = Snap(0, 400, (@"C:\", 100), (@"C:\Code", 90), (@"C:\Code\A", 80), (@"C:\Code\B", 10));

        Assert.Equal(@"C:\Code\A", Assert.Single(Growth.Grew(before, after)).Path);
        Assert.Equal(@"C:\Code\B", Assert.Single(Growth.Shrank(before, after)).Path);
    }

    [Fact]
    public void Counts_down_the_days()
    {
        var outlook = Forecast.For(1800 * GB, 240 * GB, Now, [Then(5, 340)]);

        Assert.Equal(12, outlook.DaysLeft);
        Assert.Equal(Mood.Watch, outlook.Mood);
    }

    [Fact]
    public void Stays_quiet_until_it_has_a_day_of_history()
    {
        var outlook = Forecast.For(1800 * GB, 240 * GB, Now, [Then(0.1, 340)]);

        Assert.Null(outlook.DaysLeft);
        Assert.Equal(Mood.Fine, outlook.Mood);
    }

    [Fact]
    public void Removed_things_can_go_back_on_the_map()
    {
        var tree = (Snap(0, 400, (@"C:\", 100), (@"C:\Code", 50), (@"C:\Code\Game", 20)) with { Files = new() { [@"C:\Code\film.mkv"] = 5 * GB } }).ToTree();
        var code = Assert.Single(tree.Children);
        var game = Assert.Single(code.Children);
        var film = Assert.Single(code.BigFiles);
        code.Remove(game);
        code.Remove(film);
        Assert.Equal(75 * GB, tree.TotalBytes);

        code.Return(game);
        code.Return(film);
        code.Return(game);

        Assert.Equal(100 * GB, tree.TotalBytes);
        Assert.Equal(@"C:\Code\Game", Assert.Single(code.Children).Path);
        Assert.Single(code.BigFiles);
    }

    [Fact]
    public void A_saved_check_can_be_browsed()
    {
        var tree = Snap(0, 400, (@"C:\", 100), (@"C:\Code", 50), (@"C:\Code\Game", 20)).ToTree();

        var code = Assert.Single(tree.Children);
        Assert.Equal(@"C:\Code\Game", Assert.Single(code.Children).Path);
        Assert.Equal(20 * GB, code.Children[0].TotalBytes);

        var again = Snapshot.From((Snap(0, 400, (@"C:\", 100), (@"C:\Code", 50)) with { Files = new() { [@"C:\Code\film.mkv"] = 5 * GB } }).ToTree(), 1, 1, Now).ToTree();
        Assert.Equal("film.mkv", Assert.Single(Assert.Single(again.Children).BigFiles).Name);
    }

    [Fact]
    public void Snapshots_survive_a_round_trip_and_a_broken_file()
    {
        using var temp = new TempFolder();
        var store = new SnapshotStore(temp.Path);
        store.Save(Snap(1, 400, (@"C:\", 100)));
        temp.File(@"C\20990101-000000.json.gz", 3);

        Assert.Equal(400 * GB, store.Newest(@"C:\")?.FreeBytes);
    }
}

public class RuleTests
{
    private static readonly DateTime Now = new(2026, 12, 22);

    [Fact]
    public void A_rule_without_KeepDays_offers_nothing()
    {
        using var temp = new TempFolder();
        temp.File(@"old\a.bin", 5, DateTime.Now.AddDays(-90));
        Directory.SetCreationTime(Path.Combine(temp.Path, "old"), DateTime.Now.AddDays(-90));

        Assert.Single(RuleFinder.Find([new("ok", temp.Path, "*", 30)], DateTime.Now));
        Assert.Empty(RuleFinder.Find([new("typo", temp.Path, "*", 0)], DateTime.Now));
    }

    [Theory]
    [InlineData("", "*", 7)]
    [InlineData("Downloads", "*", 7)]
    [InlineData(@"\\?\C:\Stuff", "*", 7)]
    [InlineData(@"C:\Stuff", "", 7)]
    [InlineData(@"C:\Stuff", null, 7)]
    [InlineData(@"C:\Stuff", "*", 0)]
    [InlineData(@"C:\Stuff", "*", int.MaxValue)]
    [InlineData(@"C:\", "*", 7)]
    [InlineData(@"C:\Stuff\..", "**", 7)]
    [InlineData(@"C:\Stuff\..\Windows\Temp", "*", 7)]
    [InlineData("C:/Windows/", "old*", 7)]
    public void Says_what_is_wrong_with_a_rule_and_never_uses_it(string folder, string? match, int days)
    {
        var rule = new KeepRule("odd", folder, match!, days);

        Assert.NotNull(rule.Problem());
        Assert.Empty(RuleFinder.Find([rule], DateTime.Now.AddYears(50)));
    }

    [Fact]
    public void A_whole_user_folder_is_too_much_but_part_of_it_is_fine()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.NotNull(new KeepRule("all", home + @"\", "*", 7).Problem());
        Assert.Null(new KeepRule("some", home, "backup-*", 7).Problem());
        Assert.Null(new KeepRule("inside", Path.Combine(home, "Downloads"), "*", 7).Problem());
    }

    [Fact]
    public void A_folder_that_cannot_be_read_is_skipped()
    {
        // Windows keeps this one to itself on every PC.
        var locked = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "System Volume Information");
        Assert.Empty(RuleFinder.Find([new("locked", locked, "a*", 7)], DateTime.Now));
    }

    [Fact]
    public void Rules_never_offer_what_Windows_or_programs_need()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory)!;
        var offered = new[] { root, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))! };
        // Far in the future everything counts as old, so only the protection is left to say no.
        foreach (var name in new[] { "Windows", "Program Files", "Program Files (x86)", "ProgramData", "Users", "$Recycle.Bin" })
            Assert.Empty(RuleFinder.Find([new("greedy", root, name, 1)], DateTime.Now.AddYears(50)));
        Assert.All(offered, folder => Assert.True(Protected.Covers(folder)));
        Assert.True(Protected.Covers(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.False(Protected.Covers(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")));
    }

    [Fact]
    public void Offers_only_old_matching_folders()
    {
        using var temp = new TempFolder();
        temp.File(@"OldFrames\1.png", 100, Now.AddDays(-20));
        temp.File(@"NewFrames\1.png", 100, Now.AddDays(-2));
        temp.File(@"IonFrames\1.png", 100, Now.AddDays(-20));
        temp.File(@"Assembly\stock.kit", 100, Now.AddDays(-20));
        KeepRule[] rules = [new("Frames", temp.Path, "*Frames", 7, ["IonFrames"])];

        var item = Assert.Single(RuleFinder.Find(rules, Now));

        Assert.EndsWith("OldFrames", item.Path);
        Assert.Equal(100, item.Bytes);
        temp.File(@"OldFrames\2.png", 1, Now);
        Assert.False(RuleFinder.StillClearable(item, rules, Now));
    }
}
