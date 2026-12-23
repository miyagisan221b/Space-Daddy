using System.Windows.Threading;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class SkyTests
{
    // F: used to be the same gold as the ring around what's picked.
    [Fact]
    public void No_drive_looks_like_what_is_picked() =>
        Assert.All(Enumerable.Range('A', 26), letter => Assert.True(Math.Abs(Palette.HueOf($"{(char)letter}:") - Palette.Gold) > 10));

    [Fact]
    public void A_drive_has_one_colour_everywhere_and_its_folders_keep_their_own()
    {
        FolderNode Drive(string root) => new Snapshot(root, DateTimeOffset.Now, 1, 1, new() { [root] = 90, [root + "Big"] = 60, [root + "Small"] = 30 }).ToTree();
        var (e, v) = (Drive(@"E:\"), Drive(@"V:\"));

        Assert.Equal(Palette.Amber, Hues.Of(e));
        Assert.Equal(Palette.Teal, Hues.Of(v));
        Assert.Equal(e.Children.Select(Hues.Of), v.Children.Select(Hues.Of));
        Assert.Equal(2, e.Children.Select(Hues.Of).Distinct().Count());
    }

    [Fact]
    public void The_sky_follows_you_even_when_you_change_your_mind() => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var sky = new StarField();
        Finish(sky.TintAsync(Palette.Amber));
        Assert.Equal(1, sky.Tints);

        // The first of these is out of date before it's painted.
        Finish(Task.WhenAll(sky.TintAsync(Palette.Violet), sky.TintAsync(Palette.Teal)));
        Assert.Equal((Palette.Teal, 1), (sky.Hue, sky.Tints));

        Finish(Task.WhenAll(sky.TintAsync(Palette.Violet), sky.TintAsync(null)));
        Assert.Equal((null, 0), (sky.Hue, sky.Tints));
    });

    private static void Finish(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }
}
