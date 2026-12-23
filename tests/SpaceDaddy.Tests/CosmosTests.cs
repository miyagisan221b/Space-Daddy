using System.Windows;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class CosmosTests
{
    private const long TB = 1024L * 1024 * 1024 * 1024;

    [Fact]
    public void Every_drive_can_be_picked_and_opened() => Sta.Run(() =>
    {
        var cosmos = CosmosOf(new(1000, 760), ("C", 1 * TB), ("D", 2 * TB), ("E", TB / 2), ("V", 8 * TB));
        var seen = Seen(cosmos);
        Assert.Equal([@"C:\", @"D:\", @"E:\", @"V:\"], seen.Keys.Order());

        var opened = new List<string?>();
        cosmos.Opened += s => opened.Add(s.Path);
        cosmos.Press(seen[@"D:\"][0], 2);
        Assert.Equal([@"D:\"], opened);
    });

    [Fact]
    public void Bigger_drives_take_more_room() => Sta.Run(() =>
    {
        var seen = Seen(CosmosOf(new(1000, 760), ("C", 1 * TB), ("D", 2 * TB), ("V", 8 * TB)));
        Assert.True(seen[@"V:\"].Count > seen[@"D:\"].Count);
        Assert.True(seen[@"D:\"].Count > seen[@"C:\"].Count);
    });

    [Fact]
    public void Scrolling_in_opens_the_drive_under_the_pointer_and_scrolling_out_just_stops() => Sta.Run(() =>
    {
        var cosmos = CosmosOf(new(1000, 760), ("C", 1 * TB), ("D", 2 * TB));
        var opened = new List<string?>();
        cosmos.Opened += s => opened.Add(s.Path);
        for (var i = 0; i < 12; i++) cosmos.Zoom(new(500, 380), -120);
        cosmos.UpdateLayout();
        Assert.Empty(opened);
        Assert.Equal(2, Seen(cosmos).Count);

        var at = Seen(cosmos)[@"C:\"][0];
        for (var i = 0; i < 12 && opened.Count == 0; i++) cosmos.Zoom(at, 120);
        Assert.Equal([@"C:\"], opened);
    });

    [Fact]
    public void Nothing_moves_when_only_the_free_space_changes() => Sta.Run(() =>
    {
        var cosmos = CosmosOf(new(1000, 760), ("C", 1 * TB), ("D", 2 * TB));
        var before = Seen(cosmos);
        cosmos.Show([Drive("C", TB, 0.9), Drive("D", 2 * TB, 0.1)]);
        cosmos.UpdateLayout();
        Assert.Equal(before[@"C:\"], Seen(cosmos)[@"C:\"]);
        Assert.Equal(90, cosmos.At(before[@"C:\"][0])!.Percent, 3);
    });

    [Theory]
    [InlineData(1, 1200, 800)]
    [InlineData(12, 1200, 800)]
    [InlineData(5, 120, 90)]
    [InlineData(0, 1200, 800)]
    public void Draws_any_number_of_drives_at_any_size(int count, double width, double height) => Sta.Run(() =>
    {
        var cosmos = CosmosOf(new(width, height), [.. Enumerable.Range(0, count).Select(i => (((char)('C' + i)).ToString(), (i + 1) * TB / 4))]);
        if (width > 500) Assert.Equal(count, Seen(cosmos).Count);
    });

    [Fact]
    public void Flying_in_leaves_the_way_clear() => Sta.Run(() =>
    {
        var cosmos = CosmosOf(new(1000, 760), ("C", 1 * TB), ("D", 2 * TB));
        // Nothing is on a screen here, so it arrives at once.
        cosmos.GoInto(@"C:\");
        Assert.Equal(Visibility.Collapsed, cosmos.Visibility);
        cosmos.ComeFrom(@"C:\");
        Assert.Equal(Visibility.Visible, cosmos.Visibility);
        Assert.Equal(2, Seen(cosmos).Count);
    });

    [Fact]
    public void A_drive_that_is_not_there_is_left_out() => Assert.Empty(Drives.LookAt([@"?:\".Replace('?', Enumerable.Range('A', 26).Select(c => (char)c).First(c => !Directory.Exists($@"{c}:\")))]));

    private static (Spot Spot, long Total) Drive(string letter, long total, double full) => (new Spot($"{letter}:", (long)(full * total), 100 * full, 200, new FolderNode($@"{letter}:\", null)) { Where = "Some free" }, total);

    private static CosmosView CosmosOf(Size size, params (string Letter, long Total)[] drives)
    {
        var cosmos = new CosmosView();
        cosmos.Show([.. drives.Select(d => Drive(d.Letter, d.Total, 0.5))]);
        cosmos.Measure(size);
        cosmos.Arrange(new Rect(size));
        cosmos.UpdateLayout();
        return cosmos;
    }

    /// <summary>Every place on the screen that belongs to each drive.</summary>
    private static Dictionary<string, List<Point>> Seen(CosmosView cosmos)
    {
        var seen = new Dictionary<string, List<Point>>();
        for (var x = 2.0; x < cosmos.ActualWidth; x += 8)
            for (var y = 2.0; y < cosmos.ActualHeight; y += 8)
                if (cosmos.At(new(x, y))?.Path is { } path) (seen.TryGetValue(path, out var known) ? known : seen[path] = []).Add(new(x, y));
        return seen;
    }
}
