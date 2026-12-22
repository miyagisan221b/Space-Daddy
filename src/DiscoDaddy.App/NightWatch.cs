using System.Diagnostics;
using System.IO;
using System.Security;
using DiscoDaddy.Core;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace DiscoDaddy.App;

public static class NightWatch
{
    public const string Argument = "--watch";
    private const string TaskName = "Disco Daddy nightly check";
    private const string AppId = "D20.DiscoDaddy";
    private const long BigNight = 20L * 1024 * 1024 * 1024;

    public static async Task RunAsync()
    {
        var worries = new List<(int Rank, string Title, string Detail)>();
        foreach (var drive in Settings.Load().ReadyDrives())
        {
            var now = await CheckAsync(drive);
            var history = Settings.Snapshots.Load(drive.Name);
            var outlook = Forecast.For(now.TotalBytes, now.FreeBytes, now.TakenAt, history);
            var biggest = history.Count > 1 ? Growth.Grew(history[^2], now).FirstOrDefault() : null;
            var bigNight = biggest?.Bytes >= BigNight;
            if (outlook.Mood == Mood.Fine && !bigNight) continue;

            var detail = biggest is null ? $"{Words.Size(now.FreeBytes)} free." : $"{biggest.Label} grew by {Words.Size(biggest.Bytes)}.";
            worries.Add(((int)outlook.Mood, $"{Words.Letter(drive.Name)} {Words.Describe(outlook).ToLowerInvariant()}", detail));
        }

        // One message at most, about the drive that matters most.
        if (worries.Count > 0) Tell(worries.MaxBy(w => w.Rank));
    }

    public static async Task<Snapshot> CheckAsync(DriveInfo drive, IProgress<ScanProgress>? progress = null, CancellationToken cancel = default)
    {
        var tree = await Scanner.ScanAsync(drive.Name, progress, cancel);
        return await Task.Run(() =>
        {
            var taken = Snapshot.From(tree, drive.TotalSize, drive.TotalFreeSpace, DateTimeOffset.Now);
            Settings.Snapshots.Save(taken);
            return taken;
        }, cancel);
    }

    public static Task<bool> IsOnAsync() => SchtasksAsync("/Query", "/TN", TaskName);

    public static async Task<bool> TurnOnAsync()
    {
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, TaskXml(), System.Text.Encoding.Unicode);
            return await SchtasksAsync("/Create", "/F", "/TN", TaskName, "/XML", file);
        }
        finally
        {
            File.Delete(file);
        }
    }

    public static Task<bool> TurnOffAsync() => SchtasksAsync("/Delete", "/F", "/TN", TaskName);

    private static async Task<bool> SchtasksAsync(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("schtasks.exe", arguments) { CreateNoWindow = true });
        if (process is null) return false;
        await process.WaitForExitAsync();
        return process.ExitCode == 0;
    }

    private static string TaskXml() => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>Notes how big folders are each night, so Disco Daddy can show what grew. Never deletes anything.</Description></RegistrationInfo>
          <Triggers><CalendarTrigger><StartBoundary>2026-01-01T03:45:00</StartBoundary><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger></Triggers>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>true</DisallowStartIfOnBatteries>
            <StartWhenAvailable>true</StartWhenAvailable>
            <ExecutionTimeLimit>PT1H</ExecutionTimeLimit>
            <Priority>8</Priority>
          </Settings>
          <Actions><Exec><Command>{SecurityElement.Escape(Environment.ProcessPath)}</Command><Arguments>{Argument}</Arguments></Exec></Actions>
        </Task>
        """;

    private static void Tell((int Rank, string Title, string Detail) worry)
    {
        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}")) key.SetValue("DisplayName", "Disco Daddy");

        var xml = new XmlDocument();
        xml.LoadXml($"<toast><visual><binding template=\"ToastGeneric\"><text>{SecurityElement.Escape(worry.Title)}</text><text>{SecurityElement.Escape(worry.Detail)}</text></binding></visual><audio silent=\"true\"/></toast>");
        ToastNotificationManager.CreateToastNotifier(AppId).Show(new ToastNotification(xml));
    }
}
