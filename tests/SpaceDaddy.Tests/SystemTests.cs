using System.IO;
using System.Windows;
using System.Windows.Controls;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

/// <summary>The System view, and everything between a reading and the screen.</summary>
public class SystemTests
{
    private const long GB = 1024L * 1024 * 1024;
    private static readonly DateTimeOffset Noon = new(2026, 3, 14, 12, 0, 0, TimeSpan.Zero);

    private static Vitals Reading(DateTimeOffset at, double? cpu, double? gpu = null, double memory = 50, bool isAsleep = false) =>
        new(at, cpu, gpu is null && !isAsleep ? [] : [new("Card", gpu, isAsleep)], (long)(memory * GB), 100 * GB);

    private static PcVitals Filled(string name, double cpu, int count = 40, double memory = 50)
    {
        var pc = new PcVitals(name);
        for (var i = count - 1; i >= 0; i--) pc.Take(Reading(Noon.AddSeconds(-2 * i), cpu, null, memory));
        return pc;
    }

    // ---- One PC ----

    [Fact]
    public void Unknown_is_never_shown_as_zero()
    {
        var pc = new PcVitals("attic-pc");
        Assert.Equal(("Readings off", ""), (pc.StateText, pc.CpuText));
        pc.Take(Reading(Noon, null, isAsleep: true));
        Assert.Equal(("\u2026", "Asleep", "50%"), (pc.CpuText, pc.GpuText, pc.MemoryText));
        pc.Take(Reading(Noon.AddSeconds(2), null));
        Assert.Equal(("N/A", "N/A"), (pc.CpuText, pc.GpuText));
        pc.Take(Reading(Noon.AddSeconds(4), 0, 0));
        Assert.Equal(("0%", "0%"), (pc.CpuText, pc.GpuText));
    }

    [Fact]
    public void A_quiet_pc_fades_and_then_goes_offline()
    {
        var pc = Filled("attic-pc", 20);
        Assert.True(pc is { IsLive: true, Fade: 1 });
        pc.Become(PcState.Lost);
        Assert.True(pc is { HasReading: true, CpuText: "20%", Fade: < 1 });
        Assert.StartsWith("Last seen", pc.SeenText);
        pc.Become(PcState.Away);
        Assert.True(pc is { HasReading: false, StateText: "Offline", CpuText: "" });
        Assert.StartsWith("Last seen", pc.Why);
        Assert.Null(pc.ForSorting(Metric.Cpu));
        Assert.Equal("Never seen", Away("shed-pc").Why);
    }

    private static PcVitals Away(string name)
    {
        var pc = new PcVitals(name);
        pc.Become(PcState.Away);
        return pc;
    }

    [Fact]
    public void Only_ten_minutes_are_held()
    {
        var pc = Filled("", 20, 1000);
        Assert.InRange(pc.Recent.Count, 299, 302);
        Assert.Equal(Noon, pc.Recent[^1].TakenAt);
    }

    [Fact]
    public void A_short_burst_is_no_worry_but_a_long_one_is()
    {
        var pc = Filled("", 20);
        pc.Take(Reading(Noon.AddSeconds(2), 100));
        Assert.Equal("", pc.Worry);
        for (var i = 2; i < 40; i++) pc.Take(Reading(Noon.AddSeconds(2 * i), 97));
        Assert.Equal("CPU busy", pc.Worry);
        Assert.Contains("CPU busy", pc.Spoken);
        Assert.Equal("Memory nearly full", Filled("", 97, memory: 95).Worry);
        pc.Become(PcState.Lost);
        Assert.Equal("", pc.Worry);
    }

    // ---- Reading them all ----

    private sealed class Pretend
    {
        public readonly LiveVitals Live;
        public readonly List<string> Asked = [];
        public readonly List<TimeSpan> Waits = [];
        public readonly Dictionary<string, Action<Vitals>> Seen = [];
        public readonly Dictionary<string, TaskCompletionSource> Ends = [];
        public Func<string, Task>? Answer;

        public Pretend(params string[] on)
        {
            Live = new()
            {
                Post = a => a(),
                Watch = (name, seen, cancel) =>
                {
                    Asked.Add(name);
                    Seen[name] = seen;
                    if (Answer?.Invoke(name) is { } now) return now;
                    var end = Ends[name] = new();
                    cancel.Register(() => end.TrySetCanceled());
                    return end.Task;
                },
                Wait = (time, _) =>
                {
                    Waits.Add(time);
                    return Waits.Count < 8 ? Task.CompletedTask : new TaskCompletionSource().Task;
                },
            };
            Live.Use([("", "", 2), ("attic-pc", "Attic-PC", 1), ("shed-pc", "shed-pc", 1)], on);
        }
    }

    [Fact]
    public void Other_pcs_are_only_asked_once_someone_turns_them_on() => Sta.Run(() =>
    {
        var pretend = new Pretend("ATTIC-pc");
        Assert.Empty(pretend.Asked);
        pretend.Live.Run(true);
        // SSH gets the name as it was written, because its settings care about capitals.
        Assert.Equal(["", "Attic-PC"], pretend.Asked);
        Assert.Equal([PcState.Asking, PcState.Asking, PcState.Off], pretend.Live.Pcs.Select(p => p.State));

        pretend.Seen["Attic-PC"](Reading(Noon, 5));
        Assert.True(pretend.Live.Pcs[1].IsLive);
    });

    [Fact]
    public void Nothing_is_read_once_nobody_is_looking() => Sta.Run(() =>
    {
        var pretend = new Pretend("attic-pc");
        var told = new List<bool>();
        pretend.Live.Running += told.Add;
        pretend.Live.Run(true);
        pretend.Live.Run(true);
        pretend.Live.Run(false);
        Assert.All(pretend.Ends.Values, e => Assert.True(e.Task.IsCanceled));
        Assert.Equal([true, false], told);

        // One that was already on its way.
        pretend.Seen["Attic-PC"](Reading(Noon, 5));
        Assert.False(pretend.Live.Pcs[1].IsLive);
    });

    [Fact]
    public void A_pc_that_is_off_is_asked_less_and_less_often() => Sta.Run(() =>
    {
        var pretend = new Pretend("attic-pc") { Answer = name => name.Length == 0 ? new TaskCompletionSource().Task : Task.FromException(OtherPcException.NoAnswer(name)) };
        pretend.Live.Run(true);
        SpinWait.SpinUntil(() => pretend.Waits.Count == 8, 2000);
        Assert.Equal([2, 5, 15, 30, 60, 60, 60, 60], pretend.Waits.Select(w => w.TotalSeconds));
        Assert.Equal(PcState.Away, pretend.Live.Pcs[1].State);
    });

    [Fact]
    public void Pcs_keep_their_readings_when_the_drives_change() => Sta.Run(() =>
    {
        var pretend = new Pretend("attic-pc");
        pretend.Live.Run(true);
        pretend.Seen["Attic-PC"](Reading(Noon, 5));
        var attic = pretend.Live.Pcs[1];
        pretend.Live.Use([("", "", 2), ("attic-pc", "Attic-PC", 3)], ["attic-pc"]);
        Assert.Same(attic, pretend.Live.Pcs[1]);
        Assert.Equal((3, true, 2), (attic.DriveCount, attic.IsLive, pretend.Live.Pcs.Count));
        Assert.Equal(2, pretend.Asked.Count);
    });

    // ---- Charts and dials ----

    [Fact]
    public void Gaps_in_a_chart_stay_gaps()
    {
        Mark At(int minute, double? value = 5) => new(Noon.AddMinutes(minute), value);
        var runs = VitalsChart.Runs([At(0), At(1), At(2, null), At(3), At(4), At(20), At(21)], TimeSpan.FromMinutes(1)).ToList();
        Assert.Equal([2, 2, 2], runs.Select(r => r.Count));
        Assert.Empty(VitalsChart.Runs([At(0, null)], TimeSpan.FromMinutes(1)));
        Assert.Equal("No GPU readings.", VitalsChart.Describe(Metric.Gpu, [At(0, null)]));
        Assert.Equal("CPU between 10% and 90%, 20% on average.", VitalsChart.Describe(Metric.Cpu, [new(Noon, 10, 15), new(Noon, 30, 90)]));
    }

    // The list used to draw the CPU's line in all three columns.
    [Fact]
    public void A_small_chart_shows_its_own_metric_whichever_is_set_first() => Sta.Run(() =>
    {
        var pc = Filled("", 20, memory: 70);
        Assert.All(new VitalsChart { Pc = pc, Metric = Metric.Memory }.Marks, m => Assert.Equal(70, m.Value));
        var chart = new VitalsChart { Metric = Metric.Memory, Pc = pc };
        pc.Take(Reading(Noon.AddSeconds(2), 20, memory: 80));
        Assert.Equal(80, chart.Marks[^1].Value);
    });

    [Fact]
    public void Dials_are_all_the_same_size_and_never_touch()
    {
        foreach (var size in new Size[] { new(700, 700), new(1200, 500), new(420, 900) })
            for (var count = 1; count <= 9; count++)
            {
                var dials = DialsView.Place(count, size);
                Assert.Equal(count, dials.Count);
                Assert.Single(dials.Select(d => Math.Round(d.R, 3)).Distinct());
                Assert.All(dials, d => Assert.True(d.R > 0 && d.At.X - d.R >= -0.5 && d.At.X + d.R <= size.Width + 0.5 && d.At.Y + d.R <= size.Height + 0.5, $"{count} in {size}"));
                for (var a = 0; a < count; a++)
                    for (var b = a + 1; b < count; b++) Assert.True((dials[a].At - dials[b].At).Length >= dials[a].R + dials[b].R, $"{count} in {size}");
            }
    }

    // ---- The view ----

    private static MapView MapOf(params string[] others)
    {
        DriveLook[] looks = [.. new[] { @"C:\", @"D:\" }.Concat(others.Select(o => $@"\\{o}\:")).Select(r => new DriveLook(r, "", 100 * GB, 40 * GB))];
        var map = new MapView { IsLive = false, LookAtDrives = _ => looks };
        map.ShowChips();
        return map;
    }

    private static void Check(MapView map, string choice) => ((RadioButton)map.FindName(choice)).IsChecked = true;

    [Fact]
    public void Storage_and_system_are_separate_and_storage_comes_back_where_you_were() => Sta.Run(() =>
    {
        var map = MapOf("attic-pc", "shed-pc");
        map.ShowPc("attic-pc");
        Check(map, "SystemChoice");
        Assert.True(map.IsShowingSystem);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed), (map.SystemPage.Visibility, map.SidePanel.Visibility, map.BottomBar.Visibility));
        Assert.Equal(["", "attic-pc", "shed-pc"], map.Live.Pcs.Select(p => p.Pc));

        Check(map, "ListChoice");
        Assert.True(map is { IsShowingSystem: true, SystemPage.IsList: true });
        Check(map, "StorageChoice");
        Assert.False(map.IsShowingSystem);
        Assert.Equal("attic-pc", map.CurrentPc);
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (map.SystemPage.Visibility, map.SidePanel.Visibility));
    });

    [Fact]
    public void System_works_with_only_this_pc() => Sta.Run(() =>
    {
        var map = MapOf();
        map.ShowSystem();
        Assert.Equal("", Assert.Single(map.Live.Pcs).Pc);
        Check(map, "StorageChoice");
        Assert.True(map is { IsShowingSystem: false, IsShowingDrives: true });
    });

    private static (SystemView View, LiveVitals Live) ViewOf(params PcVitals[] pcs)
    {
        var live = new LiveVitals { Post = a => a(), Watch = (_, _, _) => new TaskCompletionSource().Task };
        live.Use([.. pcs.Select(p => (p.Pc, p.Pc, 1))], pcs.Where(p => !p.IsOff).Select(p => p.Pc));
        foreach (var (now, wanted) in live.Pcs.Zip(pcs))
        {
            foreach (var reading in wanted.Recent) now.Take(reading);
            now.Become(wanted.State);
        }
        var view = new SystemView();
        view.Use(live);
        return (view, live);
    }

    private static string[] Rows(SystemView view) => [.. view.Table.Items.Cast<PcVitals>().Select(p => p.Name)];

    private static void Click(Button button) => button.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    [Fact]
    public void Pcs_with_nothing_to_compare_are_always_last() => Sta.Run(() =>
    {
        var (view, _) = ViewOf(Filled("", 30), Away("attic-pc"), Filled("shed-pc", 80), new PcVitals("media-box"), Filled("studio", 10));
        view.IsList = true;
        Click(view.CpuHead);
        Assert.Equal(["shed-pc", "This PC", "studio", "attic-pc", "media-box"], Rows(view));
        Click(view.CpuHead);
        Assert.Equal(["studio", "This PC", "shed-pc", "attic-pc", "media-box"], Rows(view));
        Click(view.NameHead);
        Assert.Equal(["This PC", "shed-pc", "studio", "attic-pc", "media-box"], Rows(view));
        Assert.Equal(["attic-pc"], view.Table.Items.Cast<PcVitals>().Where(p => p.Heading.Length > 0).Select(p => p.Name));
    });

    [Fact]
    public void Sorting_keeps_the_same_pc_picked() => Sta.Run(() =>
    {
        var (view, live) = ViewOf(Filled("", 30), Filled("shed-pc", 80));
        Assert.Equal("This PC", view.PcName.Text);
        view.Pick(live.Pcs[1]);
        view.IsList = true;
        Click(view.CpuHead);
        Click(view.CpuHead);
        Assert.Equal(("shed-pc", live.Pcs[1]), (view.PcName.Text, view.Table.SelectedItem));
        Assert.Equal([false, true], live.Pcs.Select(p => p.IsPicked));
    });

    [Fact]
    public void A_pc_with_no_readings_says_why_and_what_to_do() => Sta.Run(() =>
    {
        var (view, live) = ViewOf(Filled("", 30), new PcVitals("attic-pc"), Away("shed-pc"));
        var wanted = new List<string>();
        view.TurnOnWanted += pc => wanted.Add(pc.Name);
        view.Pick(live.Pcs[1]);
        Assert.Equal((Visibility.Visible, "Turn on", Visibility.Collapsed, false), (view.WhyPanel.Visibility, view.WhyButton.Content, view.PastPanel.Visibility, view.ProgramsButton.IsEnabled));
        Click(view.WhyButton);
        Assert.Equal(["attic-pc"], wanted);
        view.Pick(live.Pcs[2]);
        Assert.Equal("Try again now", view.WhyButton.Content);

        // What was kept from before can still be looked at.
        view.Readings = new(["shed-pc"], ["shed-pc"]);
        Assert.Equal((Visibility.Visible, Visibility.Visible), (view.WhyPanel.Visibility, view.PastPanel.Visibility));
    });

    [Fact]
    public void Longer_charts_read_what_was_kept() => Sta.Run(() =>
    {
        var (view, _) = ViewOf(Filled("", 30));
        var asked = new List<(double Days, bool Hours)>();
        view.ReadPast = (_, from, to, hours) =>
        {
            asked.Add((Math.Round((to - from).TotalDays), hours));
            return Task.FromResult<IReadOnlyList<SpaceDaddy.Core.Stretch>>([new(to.AddHours(-2), new(10, 60), null, new(40, 41), 64 * GB)]);
        };
        foreach (var button in view.Spans.Children.Cast<RadioButton>().Skip(1)) button.IsChecked = true;
        Assert.Equal([(1, false), (7, true)], asked.Take(2));
        Assert.Equal(4, asked.Count);
        Assert.Equal("10% to 60%, 10% on average", view.CpuCard.RangeText.Text);
        Assert.Equal("No readings for this time", view.GpuCard.RangeText.Text);
        Assert.Equal(Visibility.Visible, view.KeepPanel.Visibility);
        view.Readings = new(KeepsThisPc: true);
        Assert.Equal(Visibility.Collapsed, view.KeepPanel.Visibility);
    });

    [Fact]
    public void Top_processes_open_in_the_panel() => Sta.Run(() =>
    {
        var (view, _) = ViewOf(Filled("", 30));
        view.LookAtPrograms = _ => Task.FromResult<IReadOnlyList<ProgramUse>>([new("game", 1, 40, GB), new("browser", 12, 5, 8 * GB)]);
        Click(view.ProgramsButton);
        Assert.Equal(["game", "browser (12)"], view.ProgramList.Items.Cast<ProgramRow>().Select(p => p.Name));
        view.ByMemory.IsChecked = true;
        Assert.Equal(["8.0 GB", "1.0 GB"], view.ProgramList.Items.Cast<ProgramRow>().Select(p => p.Value));
        Click(view.ProgramsButton);
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (view.ProgramsPanel.Visibility, view.PastPanel.Visibility));

        view.LookAtPrograms = _ => Task.FromException<IReadOnlyList<ProgramUse>>(OtherPcException.NoAnswer("attic-pc"));
        Click(view.ProgramsButton);
        Assert.Contains("attic-pc", view.ProgramsNote.Text);
    });

    // ---- Settings, history and files ----

    [Fact]
    public void Nothing_is_on_until_it_is_turned_on()
    {
        var none = new ReadingSettings();
        Assert.True(none.Shows("") && !none.Shows("attic-pc") && !none.Keeps("") && !none.KeepsAny());
        var kept = none.WithKept("Attic-PC", true);
        Assert.True(kept.Shows("attic-pc") && kept.Keeps("attic-pc") && kept.KeepsAny() && !kept.Keeps(""));
        var off = kept.WithKept("attic-pc", false);
        Assert.True(off.Shows("attic-pc") && !off.KeepsAny());
        Assert.False(off.WithShown("attic-pc", false).Shows("attic-pc"));
    }

    [Fact]
    public void Bad_reading_settings_are_put_right()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{ "Drives": [], "Rules": [], "Readings": { "On": ["attic-pc", null, "-oProxyCommand=calc", "ATTIC-PC"], "Folder": "somewhere", "MinuteDays": -4, "HourDays": 99999999 } }""");
            var readings = Settings.Load(file).Readings;
            Assert.Equal(["attic-pc"], readings.On!);
            Assert.Equal((null, 0, ReadingSettings.LongestDays), (readings.Folder, readings.MinuteDays, readings.HourDays));

            File.WriteAllText(file, """{ "Drives": [], "Rules": [], "Readings": null }""");
            Assert.Equal((30, 365), (Settings.Load(file).Readings.MinuteDays, Settings.Load(file).Readings.HourDays));

            // Saving has to work while something else is reading.
            (Settings.Load(file) with { Readings = new(["shed-pc"], KeepsThisPc: true) }).Save(file);
            Assert.True(Settings.Load(file).Readings is { KeepsThisPc: true, On: ["shed-pc"] });
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void History_waits_in_the_usual_folder_until_the_chosen_one_is_back()
    {
        var root = Directory.CreateTempSubdirectory("space-daddy-").FullName;
        try
        {
            var (usual, chosen) = (Path.Combine(root, "usual"), Path.Combine(root, "chosen"));
            SpaceDaddy.Core.Stretch At(int minute) => new(Noon.UtcDateTime.AddMinutes(minute), new(10, 20), null, new(50, 51), 64 * GB);
            var history = new VitalsHistory(chosen, usual);

            // A file where the folder should be, which is as good as a drive that's unplugged.
            File.WriteAllText(chosen, "");
            history.Add("attic-pc", [At(0), At(1)]);
            Assert.True(Directory.Exists(Path.Combine(usual, "attic-pc")));
            Assert.Equal(2, history.Read("attic-pc", Noon.UtcDateTime, Noon.UtcDateTime.AddHours(1), false).Count);
            Assert.Equal(At(1).Start, history.Newest("attic-pc"));

            File.Delete(chosen);
            history.Add("attic-pc", [At(2)]);
            Assert.True(Directory.Exists(Path.Combine(chosen, "attic-pc")));
            Assert.Empty(new VitalsStore(usual).ReadMinutes("attic-pc", Noon.UtcDateTime, Noon.UtcDateTime.AddHours(1)));
            Assert.Equal(3, history.Read("attic-pc", Noon.UtcDateTime, Noon.UtcDateTime.AddHours(1), false).Count);

            history.MoveTo(null);
            Assert.Equal(3, new VitalsHistory(null, usual).Read("attic-pc", Noon.UtcDateTime, Noon.UtcDateTime.AddHours(1), false).Count);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Remembers_when_each_pc_was_last_seen()
    {
        var file = Path.GetTempFileName();
        try
        {
            LastSeen.Save([Filled("attic-pc", 5), Filled("", 5), new("shed-pc")], file);
            Assert.Equal(["attic-pc"], LastSeen.Load(file).Keys);
            LastSeen.Save([new("attic-pc") { LastSeen = Noon.AddDays(-1) }], file);
            Assert.Equal(Noon, LastSeen.Load(file)["attic-pc"]);
            File.WriteAllText(file, "{ half a fi");
            Assert.Empty(LastSeen.Load(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    // ---- What's running, and the recorder ----

    [Fact]
    public void Adds_up_what_each_program_uses()
    {
        static string Line(int id, string name, int ticks, int started, int pages) => $"{id} ({name}) S 1 1 1 0 -1 0 0 0 0 0 {ticks} 0 0 0 20 0 1 0 {started} 0 {pages} 0";
        var before = $"cpu 100 0 0 900 0 0 0 0 0 0\n{Line(1, "web (1) x", 50, 10, 100)}\n{Line(2, "web (1) x", 0, 11, 100)}\n{Line(3, "old", 900, 12, 1)}\nnonsense\nEND\n";
        var after = $"cpu 200 0 0 1000 0 0 0 0 0 0\n{Line(1, "web (1) x", 70, 10, 100)}\n{Line(2, "web (1) x", 20, 11, 100)}\n{Line(3, "new", 10, 99, 1)}\nEND\n";
        var found = Programs.Read("Welcome!\nSPACE\n4096\n" + before + after)!;
        Assert.Equal([("web (1) x", 2, 20d, 200 * 4096L), ("new", 1, 5d, 4096L)], found.Select(p => (p.Name, p.Count, p.Cpu, p.Memory)));
        Assert.Null(Programs.Read("'sh' is not recognized"));
        Assert.Null(Programs.Read("SPACE\n4096\n" + before));
    }

    [Fact]
    public async Task Finds_what_is_running_here()
    {
        var found = await Programs.LookAsync("");
        Assert.True(found.Count > 5);
        Assert.All(found, p => Assert.True(p.Cpu is >= 0 and <= 100 && p.Memory >= 0 && p.Count > 0 && !p.Name.Contains('#')));
        Assert.True(found.Sum(p => p.Memory) > GB / 4);
    }

    [Fact]
    public void Collects_only_what_is_new_and_only_when_it_all_arrived()
    {
        var said = $"Welcome!\n{VitalsStore.Header}\n2026-03-14 12:00,10.0,20.0,,,50.0,51.0,64000\n2026-03-14 12:01,10.0,20.0,,,50.0,51.0,64000\nSPACE FINE\nSPACE END\n";
        var (minutes, isRunning) = OtherRecorder.Read("attic-pc", said, Noon.UtcDateTime);
        Assert.Equal(Noon.UtcDateTime.AddMinutes(1), Assert.Single(minutes).Start);
        Assert.True(isRunning);
        Assert.Equal(2, OtherRecorder.Read("attic-pc", said.Replace("SPACE FINE\n", ""), null).Minutes.Count);
        Assert.False(OtherRecorder.Read("attic-pc", said.Replace("SPACE FINE\n", ""), null).IsRunning);
        Assert.Throws<OtherPcException>(() => OtherRecorder.Read("attic-pc", said.Replace("SPACE END\n", ""), null));
    }

    [Fact]
    public void The_recorder_is_filled_in_and_asks_for_no_admin_rights()
    {
        var script = OtherRecorder.InstallScript();
        Assert.DoesNotContain("\r", script);
        Assert.DoesNotContain("sudo", script);
        Assert.Contains($"echo {VitalsStore.Header} >", script);
        Assert.Contains($"-mtime +{OtherRecorder.HoldsDays} ", script);
        Assert.All(new[] { "HEADER", "HOLDS", "\nSCRIPT\n", "\nSERVICE\n" }, left => Assert.DoesNotContain(left, script));
        Assert.Equal(4, script.Split("SPACE_DADDY_FILE").Length - 1);
    }
}
