using System.Text;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class VitalsTests
{
    private const long GB = 1024L * 1024 * 1024;
    private static readonly DateTime Noon = new(2026, 3, 14, 12, 0, 0, DateTimeKind.Utc);

    private static Stretch At(DateTime start, double cpu = 10) => new(start, new(cpu, cpu + 5), null, new(50, 51), 64 * GB);

    private static List<Stretch> Minutes(DateTime from, int count, double cpu = 10) => [.. Enumerable.Range(0, count).Select(i => At(from.AddMinutes(i), cpu))];

    private static async Task<List<Vitals>> Listen(string said)
    {
        var seen = new List<Vitals>();
        await OtherVitals.ListenAsync("attic-pc", new MemoryStream(Encoding.UTF8.GetBytes(said)), seen.Add, default);
        return seen;
    }

    [Fact]
    public async Task Reads_what_a_linux_pc_sends()
    {
        var seen = await Listen("Welcome to attic-pc!\nV 1 2 3 4\nSPACE\nG Navi 48 [Radeon AI PRO]\nG \nG Old Card\nV 100 1000 8000 6000 Z 40 -\nV 150 1200 8000 2000 Z 70 -\n");

        Assert.Equal(2, seen.Count);
        Assert.Null(seen[0].Cpu);
        Assert.Equal(25, seen[0].Memory);
        Assert.Equal(25, seen[1].Cpu);
        Assert.Equal((6000 * 1024, 8000 * 1024), (seen[1].MemoryUsed, seen[1].MemoryTotal));
        Assert.Equal(["Radeon AI PRO", "GPU 2", "Old Card"], seen[1].Gpus.Select(g => g.Name));
        Assert.Equal([null, 70, null], seen[1].Gpus.Select(g => g.Percent));
        Assert.Equal([true, false, false], seen[1].Gpus.Select(g => g.IsAsleep));
        Assert.Equal(70, seen[1].Gpu);
        Assert.False(seen[1].IsGpuAsleep);
    }

    [Fact]
    public async Task What_a_pc_does_not_say_is_unknown_and_never_zero()
    {
        var seen = await Listen("SPACE\nV 100 1000 0 0\nV 100 1000 0 0\nV\nV 5\nV a b c d\nV 9 9 9 9 9\n");
        Assert.Equal(2, seen.Count);
        Assert.All(seen, r => Assert.Equal((null, null, null, false), (r.Cpu, r.Gpu, r.Memory, r.IsGpuAsleep)));
    }

    [Fact]
    public async Task Sleeping_graphics_cards_are_asleep_and_not_idle()
    {
        var reading = Assert.Single(await Listen("SPACE\nG \nG \nV 1 2 8 4 Z Z\n"));
        Assert.Null(reading.Gpu);
        Assert.True(reading.IsGpuAsleep);
    }

    [Fact]
    public async Task A_pc_that_is_not_linux_says_so()
    {
        Assert.False(await OtherVitals.ListenAsync("attic-pc", new MemoryStream("'exec' is not recognized\n"u8.ToArray()), _ => { }, default));
        await Assert.ThrowsAsync<OtherPcException>(() => OtherVitals.WatchAsync("-oProxyCommand=calc", _ => { }, default));
    }

    [Fact]
    public void A_card_is_as_busy_as_its_busiest_part()
    {
        (string, double)[] engines =
        [
            ("pid_1_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 30), ("pid_2_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 25),
            ("pid_1_luid_0x00000000_0x0000AAAA_phys_0_eng_3_engtype_Copy", 40), ("pid_1_luid_0x00000000_0x0000BBBB_phys_0_eng_0_engtype_3D", 99), ("nonsense", 100),
        ];
        var card = Assert.Single(LocalVitals.AddUp(engines, new Dictionary<string, string> { ["0x00000000_0x0000AAAA"] = "Big Card" }));
        Assert.Equal(new GpuVitals("Big Card", 55), card);
        Assert.Equal(["GPU 1", "GPU 2"], LocalVitals.AddUp(engines, new Dictionary<string, string>()).Select(g => g.Name));
    }

    [Fact]
    public async Task Reads_this_pc()
    {
        using var local = new LocalVitals();
        await Task.Delay(200);
        var now = local.Read();
        Assert.InRange(now.Cpu!.Value, 0, 100);
        Assert.InRange(now.Memory!.Value, 1, 100);
        Assert.All(now.Gpus, g => Assert.InRange(g.Percent!.Value, 0, 100));
        local.Dispose();
        Assert.Null(local.Read().Cpu);
    }

    [Fact]
    public void Gathers_readings_into_minutes()
    {
        var maker = new MinuteMaker();
        Vitals Reading(int second, double? cpu) => new(new DateTimeOffset(Noon.AddSeconds(second)), cpu, [], 1, 4);

        Assert.Null(maker.Add(Reading(5, null)));
        Assert.Null(maker.Add(Reading(25, 10)));
        Assert.Null(maker.Add(Reading(55, 30)));
        Assert.Equal(new(Noon, new(20, 30), null, new(25, 25), 4), maker.Add(Reading(125, 90)));
        // Nothing was read at 12:01, so there's no minute for it.
        Assert.Equal(Noon.AddMinutes(2), maker.Add(Reading(180, 0))!.Start);
    }

    [Fact]
    public void Saves_minutes_and_adds_up_hours()
    {
        using var temp = new TempFolder();
        var store = new VitalsStore(temp.Path);
        store.Add("", Minutes(Noon, 60, 10));
        store.Add("attic-pc", Minutes(Noon, 5, 80));
        foreach (var minute in Minutes(Noon.AddHours(1), 30, 40)) store.Add("", [minute]);

        Assert.Equal(90, store.ReadMinutes("", Noon, Noon.AddHours(5)).Count);
        Assert.Equal(At(Noon.AddMinutes(3)), store.ReadMinutes("", Noon.AddMinutes(3), Noon.AddMinutes(4)).Single());
        Assert.Equal([(Noon, 10d), (Noon.AddHours(1), 40d)], store.ReadHours("", Noon, Noon.AddHours(5)).Select(h => (h.Start, h.Cpu!.Value.Average)));
        Assert.Null(store.ReadHours("", Noon, Noon.AddHours(5))[0].Gpu);
        Assert.Equal(["", "attic-pc"], store.Pcs().Order());
        Assert.Equal(Noon.AddMinutes(89), store.Newest(""));
        Assert.Null(store.Newest("shed-pc"));
        Assert.True(store.TotalBytes() > 1000);
        Assert.Single(Directory.GetFiles(Path.Combine(temp.Path, "This PC", "hours")));
    }

    // The app can close at any moment, and the rest of the hour never comes.
    [Fact]
    public void An_hour_cut_short_is_still_added_up_later()
    {
        using var temp = new TempFolder();
        new VitalsStore(temp.Path).Add("", Minutes(Noon, 20));
        var store = new VitalsStore(temp.Path);
        store.Add("", Minutes(Noon.AddDays(3), 1));
        store.Tidy(new(1, KeepVitals.Forever), Noon.AddDays(3));
        Assert.Equal([Noon, Noon.AddDays(3)], store.ReadHours("", Noon, Noon.AddDays(9)).Select(h => h.Start));
    }

    [Fact]
    public void Minutes_that_arrive_late_go_where_they_belong()
    {
        using var temp = new TempFolder();
        var store = new VitalsStore(temp.Path);
        store.Add("attic-pc", Minutes(Noon.AddHours(2), 2));
        store.Add("attic-pc", Minutes(Noon, 60, 70));
        store.Add("attic-pc", Minutes(Noon, 1, 10));

        var minutes = store.ReadMinutes("attic-pc", Noon, Noon.AddDays(1));
        Assert.Equal(62, minutes.Count);
        Assert.Equal(minutes.OrderBy(m => m.Start), minutes);
        Assert.Equal([69, 10], store.ReadHours("attic-pc", Noon, Noon.AddDays(1)).Select(h => h.Cpu!.Value.Average));
    }

    [Fact]
    public void A_line_cut_short_only_loses_that_line()
    {
        using var temp = new TempFolder();
        var store = new VitalsStore(temp.Path);
        store.Add("", Minutes(Noon, 3));
        var file = Directory.GetFiles(Path.Combine(temp.Path, "This PC", "minutes")).Single();
        File.WriteAllText(file, File.ReadAllText(file)[..^12]);
        store.Add("", Minutes(Noon.AddMinutes(3), 1));
        Assert.Equal([0, 1, 3], store.ReadMinutes("", Noon, Noon.AddHours(1)).Select(m => m.Start.Minute));
        Assert.All(File.ReadAllLines(file).Skip(1), line => Assert.NotNull(VitalsStore.Read(line)));
    }

    [Fact]
    public void Only_removes_its_own_files_once_they_are_too_old()
    {
        using var temp = new TempFolder();
        var store = new VitalsStore(temp.Path);
        store.Add("", Minutes(Noon.AddDays(-40), 1));
        store.Add("", Minutes(Noon.AddDays(-20), 1));
        store.Add("", Minutes(Noon, 1));
        var home = Path.Combine(temp.Path, "This PC", "minutes");
        var others = new[] { Path.Combine(home, "2020-01-01.csv"), Path.Combine(home, "notes.csv"), Path.Combine(temp.Path, "2020-01-01.csv") };
        foreach (var file in others) File.WriteAllText(file, "mine\n");

        Assert.Equal((0, 0), store.TooOld(new(KeepVitals.Forever, KeepVitals.Forever), Noon));
        Assert.Equal((2, 0), store.TooOld(new(10, 30), Noon.AddDays(5)));
        Assert.Equal((3, 1), store.TooOld(new(10, 30), Noon.AddDays(20)));
        store.Tidy(new(30, 365), Noon);

        Assert.All(others, file => Assert.True(File.Exists(file)));
        Assert.Equal(2, store.ReadMinutes("", Noon.AddDays(-90), Noon.AddDays(1)).Count);
        Assert.Equal(3, store.ReadHours("", Noon.AddDays(-90), Noon.AddDays(1)).Count);
    }

    [Fact]
    public void Moves_to_another_folder_and_joins_what_is_there()
    {
        using var temp = new TempFolder();
        var (from, to) = (new VitalsStore(Path.Combine(temp.Path, "a")), new VitalsStore(Path.Combine(temp.Path, "b")));
        from.Add("", Minutes(Noon, 90));
        from.Add("attic-pc", Minutes(Noon, 2));
        to.Add("", Minutes(Noon.AddHours(2), 5));
        var note = Path.Combine(from.Folder, "This PC", "note.txt");
        File.WriteAllText(note, "mine");

        from.MoveTo(from);
        from.MoveTo(to);

        Assert.Empty(from.Pcs());
        Assert.True(File.Exists(note));
        Assert.False(Directory.Exists(Path.Combine(from.Folder, "attic-pc")));
        Assert.Equal(95, to.ReadMinutes("", Noon, Noon.AddDays(1)).Count);
        Assert.Equal(3, to.ReadHours("", Noon, Noon.AddDays(1)).Count);
        Assert.Equal(2, to.ReadMinutes("attic-pc", Noon, Noon.AddDays(1)).Count);
    }

    [Fact]
    public void Two_writers_at_once_lose_nothing()
    {
        using var temp = new TempFolder();
        Parallel.For(0, 40, i => new VitalsStore(temp.Path).Add("", [At(Noon.AddMinutes(i))]));
        Assert.Equal(40, new VitalsStore(temp.Path).ReadMinutes("", Noon, Noon.AddHours(1)).Count);
    }

    [Fact]
    public void Says_when_the_folder_cannot_be_written_to()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "not a folder");
        File.WriteAllText(file, "");
        Assert.ThrowsAny<IOException>(() => new VitalsStore(file).Add("", Minutes(Noon, 1)));
    }

    // People open these in Excel, and it only knows a full stop if the file is always written the same way.
    [Fact]
    public void Numbers_are_written_the_same_way_in_every_country()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new("de-DE");
        try
        {
            var line = VitalsStore.Line(new(Noon, new(12.34, 50), null, new(1, 2), 2 * GB));
            Assert.Equal("2026-03-14 12:00,12.3,50,,,1,2,2048", line);
            Assert.Equal(new Stretch(Noon, new(12.3, 50), null, new(1, 2), 2 * GB), VitalsStore.Read(line));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }
}
