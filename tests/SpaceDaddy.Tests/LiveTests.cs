using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class GlanceTests
{
    private const int MB = 1024 * 1024;

    private static IReadOnlySet<string> Known(FolderNode node) => node.Children.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public async Task One_look_gives_the_same_answer_as_a_full_read()
    {
        using var temp = new TempFolder();
        temp.File(@"Big\a.bin", 30 * MB);
        temp.File(@"Going\a.bin", 25 * MB);
        temp.File(@"small\a.bin", 1000);
        temp.File("loose.txt", 500);
        var tree = Snapshot.From(await Scanner.ScanAsync(temp.Path), 1, 1, DateTimeOffset.Now).ToTree();
        var before = tree.TotalBytes;

        Directory.Delete(Path.Combine(temp.Path, "Going"), true);
        temp.File(@"New\deep\b.bin", 40 * MB);
        temp.File(@"small\b.bin", 2000);
        temp.File("film.mp4", 21 * MB);
        var glance = Scanner.LookAt(temp.Path, Known(tree));

        Assert.NotNull(glance);
        Assert.True(tree.Freshen(glance));
        var full = await Scanner.ScanAsync(temp.Path);
        Assert.NotEqual(before, tree.TotalBytes);
        Assert.Equal(full.TotalBytes, tree.TotalBytes);
        Assert.Equal(["Big", "New"], tree.Children.Select(c => c.Name).Order());
        Assert.Equal("film.mp4", Assert.Single(tree.BigFiles).Name);
        Assert.Equal(Path.Combine(temp.Path, "New", "deep"), tree.Nearest(Path.Combine(temp.Path, "New", "deep")).Path);
    }

    [Fact]
    public void A_change_deep_down_reaches_every_folder_above()
    {
        using var temp = new TempFolder();
        temp.File(@"One\Two\a.bin", 3 * MB);
        var two = Path.Combine(temp.Path, "One", "Two");
        var tree = new Snapshot(temp.Path, DateTimeOffset.Now, 1, 1, new() { [temp.Path] = 90, [Path.Combine(temp.Path, "One")] = 80, [two] = 70 }).ToTree();

        Assert.True(Scanner.LookAt(two, new HashSet<string>()) is { } glance && tree.Nearest(two).Freshen(glance) is var _);
        Assert.Equal(3 * MB + 20, tree.TotalBytes);
        Assert.Equal(3 * MB + 10, tree.Children[0].TotalBytes);
    }

    [Fact]
    public void Leaves_alone_a_folder_that_has_gone()
    {
        using var temp = new TempFolder();
        Assert.Null(Scanner.LookAt(Path.Combine(temp.Path, "gone"), new HashSet<string>()));
    }
}

public class LiveDriveTests
{
    private static async Task<bool> SoonAsync(Func<bool> isTrue)
    {
        for (var i = 0; i < 100 && !isTrue(); i++) await Task.Delay(50);
        return isTrue();
    }

    [Fact]
    public async Task Hears_which_folder_changed()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(Path.Combine(temp.Path, "Deep", "Down"));
        using var live = LiveDrive.Watch(temp.Path);
        Assert.NotNull(live);

        temp.File(@"Deep\Down\a.bin", 1000);
        var heard = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.True(await SoonAsync(() =>
        {
            heard.UnionWith(live.Take());
            return heard.Contains(Path.Combine(temp.Path, "Deep", "Down"));
        }));

        live.PutBack("later");
        Assert.Contains("later", live.Take());
        Assert.False(live.HasMissedSome());
    }

    [Fact]
    public void Says_when_a_drive_cannot_be_watched() => Assert.Null(LiveDrive.Watch(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())));

    // Windows refuses to eject a drive that something is watching, so the app has to let go when asked.
    [Theory]
    [InlineData(DeviceNotice.WantsToLeave, false, true)]
    [InlineData(DeviceNotice.Other, true, true)]
    [InlineData(DeviceNotice.Other, false, false)]
    [InlineData(0x0007, false, false)]
    public void Lets_go_only_when_its_own_drive_is_leaving(int what, bool isLock, bool shouldLetGo) => Sta.Run(() =>
    {
        const int hidden = -3;
        using var temp = new TempFolder();
        using var window = new HwndSource(new HwndSourceParameters("test") { ParentWindow = hidden, WindowStyle = 0 });
        using var live = LiveDrive.Watch(temp.Path, window);
        Assert.True(live is { CanHearEjecting: true });
        var letGo = 0;
        live.LetGo += () => letGo++;

        Send(window, what, new() { Type = DeviceNotice.ForHandle, Notice = 12345, Event = DeviceNotice.Lock });
        Assert.Equal(0, letGo);
        Send(window, what, new() { Type = DeviceNotice.ForHandle, Notice = live.Notice, Event = isLock ? DeviceNotice.Lock : Guid.Empty });
        Assert.Equal(shouldLetGo ? 1 : 0, letGo);
    });

    private static void Send(HwndSource window, int what, DeviceNotice notice)
    {
        const int deviceChange = 0x0219;
        var about = Marshal.AllocHGlobal(Marshal.SizeOf<DeviceNotice>());
        try
        {
            Marshal.StructureToPtr(notice with { Size = Marshal.SizeOf<DeviceNotice>() }, about, false);
            SendMessage(window.Handle, deviceChange, what, about);
        }
        finally
        {
            Marshal.FreeHGlobal(about);
        }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint what, nint about);
}

public class LiveListTests
{
    private static FolderRow Row(string name, long bytes, int depth = 0) => new(new(name, bytes, 1, 1), depth);

    [Fact]
    public void Updates_rows_in_place_so_nothing_jumps()
    {
        FolderRow[] first = [Row("a", 5), Row("b", 4), Row("c", 3), Row("d", 2)];
        var rows = new ObservableCollection<FolderRow>(first);
        var told = 0;
        first[2].PropertyChanged += (_, _) => told++;

        FolderRow.Sync(rows, [Row("c", 9), Row("a", 5), Row("new", 4), Row("d", 2)]);

        Assert.Equal(["c", "a", "new", "d"], rows.Select(r => r.Spot.Name));
        Assert.Equal(9, rows[0].Spot.Bytes);
        Assert.Same(first[2], rows[0]);
        Assert.Same(first[0], rows[1]);
        Assert.Same(first[3], rows[3]);
        Assert.Equal(1, told);
    }

    [Fact]
    public void Stars_stay_put_for_small_changes()
    {
        var drawn = new Dictionary<string, long> { [""] = 1000, ["a"] = 600, ["b"] = 400 };
        Assert.False(MapView.HasMoved(drawn, new() { [""] = 1010, ["a"] = 610, ["b"] = 400 }));
        Assert.False(MapView.HasMoved(drawn, new() { [""] = 1005, ["a"] = 600, ["b"] = 400, ["tiny"] = 5 }));
        Assert.True(MapView.HasMoved(drawn, new() { [""] = 1100, ["a"] = 700, ["b"] = 400 }));
        Assert.True(MapView.HasMoved(drawn, new() { [""] = 600, ["a"] = 600 }));
    }
}
