using System.IO;
using System.Windows;
using System.Windows.Threading;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Joins the System view and its settings to the readings, and to the history that's kept of them.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _collect = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly HashSet<string> _saidStopped = new(StringComparer.OrdinalIgnoreCase);
    private VitalsHistory _history = new(null);
    private bool _isCollecting;

    private void ConnectReadings()
    {
        var page = MapPage.SystemPage;
        page.ReadPast = (pc, from, to, hours) =>
        {
            var history = _history;
            return Task.Run(() => history.Read(pc, from, to, hours));
        };
        page.TurnOnWanted += pc => ShowReadingsAsync(pc.SshName, true).Go();
        page.KeepWanted += pc => KeepReadingsAsync(pc.Pc.Length == 0 ? "" : pc.SshName, true).Go();
        SettingsView.ShowReadings = (choice, on) => ShowReadingsAsync(choice.SshName, on);
        SettingsView.KeepReadings = (choice, on) => KeepReadingsAsync(choice.SshName, on);
        SettingsView.KeepFor = KeepForAsync;
        SettingsView.MoveHistory = MoveHistoryAsync;

        var seen = new Lazy<Dictionary<string, DateTimeOffset>>(() => LastSeen.Load());
        MapPage.Live.LastHeard = pc => pc.Length == 0 ? null : seen.Value.TryGetValue(pc, out var when) ? when : LastCheckOf(pc);
        MapPage.Live.Running += on =>
        {
            _collect.IsEnabled = on;
            if (on) CollectAsync().Go();
            else LastSeen.Save(MapPage.Live.Pcs);
        };
        _collect.Tick += (_, _) => CollectAsync().Go();
        StateChanged += (_, _) => MapPage.IsAsleep = WindowState == WindowState.Minimized;
    }

    // Reading a drive needed an answer too, so that's the next best thing.
    private DateTimeOffset? LastCheckOf(string pc) => _settings.Drives.Where(d => OtherPc.Is(d) && Pc.Of(d) == pc).Select(d => Settings.Snapshots.Latest(d)?.TakenAt).Max();

    private void UseReadings()
    {
        _history = new(_settings.Readings.Folder);
        MapPage.Readings = _settings.Readings;
    }

    // It starts at sign-in, but an update stops it, and so can Task Manager.
    private async Task StartRecorderAsync()
    {
        var (readings, history) = (_settings.Readings, _history);
        await Task.Run(() =>
        {
            Recorder.Match(readings.KeepsAny());
            history.Tidy(readings.HowLong());
        });
    }

    /// <summary>Brings in what other PCs have noted by themselves, so their charts are up to date.</summary>
    private async Task CollectAsync()
    {
        if (_isCollecting) return;
        _isCollecting = true;
        try
        {
            var (readings, history) = (_settings.Readings, _history);
            var stopped = await Task.Run(() => Recorder.CollectAsync(history, readings));
            await MapPage.SystemPage.LookBackAsync();
            foreach (var pc in stopped.Where(_saidStopped.Add)) SayWhenFree($"The recorder on {pc} has stopped, so its history isn't being kept.", "Start it again", () => KeepReadingsAsync(pc, true, false));
        }
        finally
        {
            _isCollecting = false;
        }
    }

    private Task<bool> ShowReadingsAsync(string pc, bool on) => ChangeAsync(s => s with { Readings = s.Readings.WithShown(pc, on) });

    /// <param name="pc">Empty for this PC.</param>
    /// <param name="ask">Ask first before putting anything on another PC.</param>
    private async Task<bool> KeepReadingsAsync(string pc, bool on, bool ask = true)
    {
        if (pc.Length > 0)
        {
            if (on && ask && !await AskAsync(new($"Put a recorder on {pc}?", "It's a small script that notes CPU, GPU and memory each minute, even while this PC is off. It uses no admin rights, and holds up to 30 days until Space Daddy collects it.\n\nTurning off Keep history removes it.", "Put it there"))) return false;
            var problem = "";
            await RunJobAsync(on ? $"Setting up the recorder on {pc}" : $"Removing the recorder from {pc}", 0, false, async (_, _) =>
            {
                try
                {
                    var history = _history;
                    if (on) await OtherRecorder.TurnOnAsync(pc);
                    else await Task.Run(async () =>
                    {
                        // What it's still holding comes here first, so nothing is lost.
                        var (minutes, _) = await OtherRecorder.CollectAsync(pc, history.Newest(pc));
                        history.Add(pc, minutes);
                        await OtherRecorder.TurnOffAsync(pc);
                    });
                }
                catch (OtherPcException e)
                {
                    problem = e.Message;
                }
            });
            if (problem.Length > 0)
            {
                // One that's gone for good would otherwise be asked for its history forever.
                if (on || !await AskAsync(new($"Stop collecting from {pc} anyway?", $"{problem}\n\nIf that PC comes back, its recorder will still be running there. Turn Keep history on and off again then to remove it.", "Stop collecting")))
                {
                    Say(problem);
                    return false;
                }
            }
        }
        if (!await ChangeAsync(s => s with { Readings = s.Readings.WithKept(pc, on) })) return false;
        _saidStopped.Remove(pc);
        await StartRecorderAsync();
        Say(on ? $"Keeping the history of {Pc.Name(pc)} from now on." : $"Stopped keeping the history of {Pc.Name(pc)}. What you have so far is still here.");
        if (MapPage.IsShowingSystem) CollectAsync().Go();
        return true;
    }

    private async Task<bool> KeepForAsync(KeepVitals keep)
    {
        var history = _history;
        var (days, months) = await Task.Run(() => history.TooOld(keep));
        if (days + months > 0)
        {
            string[] parts = [days == 0 ? "" : $"{(days == 1 ? "1 day" : $"{days} days")} of minutes", months == 0 ? "" : $"{(months == 1 ? "1 month" : $"{months} months")} of hours"];
            if (!await AskAsync(new("Remove older history?", $"That's {string.Join(" and ", parts.Where(p => p.Length > 0))}. This can't be undone.", "Remove it", true))) return false;
        }
        if (!await ChangeAsync(s => s with { Readings = s.Readings with { MinuteDays = keep.MinuteDays, HourDays = keep.HourDays } })) return false;
        await Task.Run(() => history.Tidy(keep));
        return true;
    }

    private async Task MoveHistoryAsync(string? folder)
    {
        if (string.Equals(folder, _settings.Readings.Folder, StringComparison.OrdinalIgnoreCase)) return;
        if (folder is not null && !await Task.Run(() => CanWriteTo(folder)))
        {
            Say("Space Daddy can't save anything in that folder. Pick another one.");
            return;
        }
        var old = _history;
        // The recorder has to use the new folder before the old one is emptied, or it would leave a minute behind.
        if (!await ChangeAsync(s => s with { Readings = s.Readings with { Folder = folder } })) return;
        try
        {
            await RunJobAsync("Moving the history", 0, false, (_, _) => Task.Run(() => old.MoveTo(folder)));
            Say("The history is kept there from now on.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Write(e);
            Say($"New history goes there from now on, but some of the old history is still in {old.Folder}.");
        }
    }

    private static bool CanWriteTo(string folder)
    {
        var test = Path.Combine(folder, $"space-daddy-{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(test, "");
            File.Delete(test);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
