using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>
/// Keeps the history of CPU, GPU and memory going while the app is closed. It's this same program with no window, started when you sign in.
/// It notes this PC every minute, and collects what other PCs noted for themselves once an hour.
/// </summary>
public static class Recorder
{
    public const string Argument = "--record";

    /// <summary>Asks a recorder that's running to finish. The installer uses this, because a program that's running can't be replaced.</summary>
    public const string StopArgument = "--stop-recording";

    // The installer removes this by name when the app is uninstalled.
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Space Daddy recorder";
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan BetweenCollecting = TimeSpan.FromHours(1);
    private static readonly TimeSpan LongestGoodbye = TimeSpan.FromSeconds(5);

    private static string BellName => $@"Local\SpaceDaddy recorder {Settings.Home.Replace('\\', '/').ToUpperInvariant()}";

    // A copy that's only being tried out shouldn't start itself every day.
    private static bool IsRealCopy => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SPACE_DADDY_HOME"));

    /// <summary>Starts it or stops it, now and at every sign-in.</summary>
    public static void Match(bool isWanted)
    {
        if (IsRealCopy)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (isWanted) key.SetValue(RunName, $"\"{Environment.ProcessPath}\" {Argument}");
            else key.DeleteValue(RunName, false);
        }
        if (!isWanted) Stop();
        else if (!IsRunning() && Environment.ProcessPath is { } program) Process.Start(new ProcessStartInfo(program, [Argument]) { UseShellExecute = false })?.Dispose();
    }

    public static bool IsRunning()
    {
        if (!EventWaitHandle.TryOpenExisting(BellName, out var bell)) return false;
        bell.Dispose();
        return true;
    }

    /// <summary>Waits until it has really gone, so its file can be replaced.</summary>
    public static void Stop()
    {
        if (!EventWaitHandle.TryOpenExisting(BellName, out var bell)) return;
        using (bell) bell.Set();
        var patience = Stopwatch.StartNew();
        while (IsRunning() && patience.Elapsed < LongestGoodbye) Thread.Sleep(50);
    }

    public static async Task RunAsync()
    {
        using var bell = new EventWaitHandle(false, EventResetMode.ManualReset, BellName, out var isFirst);
        if (!isFirst) return;
        using var stop = new CancellationTokenSource();
        var wait = ThreadPool.RegisterWaitForSingleObject(bell, (_, _) => stop.Cancel(), null, Timeout.Infinite, true);
        try
        {
            // Off the thread that draws, because there's nothing to draw.
            await Task.Run(() => KeepGoingAsync(stop.Token));
        }
        catch (OperationCanceledException)
        {
            // Asked to stop. At most a minute is lost.
        }
        finally
        {
            wait.Unregister(null);
        }
    }

    private static async Task KeepGoingAsync(CancellationToken stop)
    {
        using var local = new LocalVitals();
        var maker = new MinuteMaker();
        var readings = Settings.Load().Readings;
        var collected = DateTime.MinValue;
        var complained = DateTime.MinValue;
        while (readings.KeepsAny())
        {
            await Task.Delay(Between, stop).ConfigureAwait(false);
            if (maker.Add(local.Read()) is not { } minute) continue;
            try
            {
                // Read again each time, so a change made in the app is followed within a minute.
                readings = Settings.Load().Readings;
                var history = new VitalsHistory(readings.Folder);
                if (readings.KeepsThisPc) history.Add(Pc.This, [minute]);
                if (DateTime.UtcNow - collected < BetweenCollecting) continue;
                collected = DateTime.UtcNow;
                await CollectAsync(history, readings, stop).ConfigureAwait(false);
                history.Tidy(readings.HowLong());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // A full disk would say so every minute.
                if (DateTime.UtcNow - complained < BetweenCollecting) continue;
                complained = DateTime.UtcNow;
                Trouble.Write(e);
            }
        }
    }

    /// <summary>Gets what other PCs have noted since last time. One that's off keeps it until it's back.</summary>
    /// <returns>The PCs that are on, but whose recorder has stopped.</returns>
    public static async Task<IReadOnlyList<string>> CollectAsync(VitalsHistory history, ReadingSettings readings, CancellationToken cancel = default)
    {
        var stopped = await Task.WhenAll((readings.Kept ?? []).Select(async name =>
        {
            try
            {
                var (minutes, isRunning) = await OtherRecorder.CollectAsync(name, history.Newest(name), cancel).ConfigureAwait(false);
                history.Add(name, minutes);
                return isRunning ? null : name;
            }
            catch (OtherPcException)
            {
                // Off, asleep or away from home. The System view says so when someone looks.
                return null;
            }
        })).ConfigureAwait(false);
        return [.. stopped.OfType<string>()];
    }
}

/// <summary>When each PC was last heard from, so one that's off can still say so after the app has been closed.</summary>
public static class LastSeen
{
    private static string UsualFile => Path.Combine(Settings.Home, "seen.json");

    public static Dictionary<string, DateTimeOffset> Load(string? file = null)
    {
        file ??= UsualFile;
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(file)) ?? [] : [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Only costs a time on the screen, and the next save puts it right.
            return [];
        }
    }

    public static void Save(IEnumerable<PcVitals> pcs, string? file = null)
    {
        file ??= UsualFile;
        var seen = Load(file);
        var isNew = false;
        foreach (var pc in pcs)
            if (pc.Pc.Length > 0 && pc.LastSeen is { } when && (!seen.TryGetValue(pc.Pc, out var known) || known < when)) (seen[pc.Pc], isNew) = (when, true);
        if (!isNew) return;
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(seen));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Write(e);
        }
    }
}
