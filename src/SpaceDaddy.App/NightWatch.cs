using System.Diagnostics;
using System.IO;
using System.Security;
using SpaceDaddy.Core;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace SpaceDaddy.App;

public static class NightWatch
{
    public const string Argument = "--watch";
    private const string TaskName = "Space Daddy nightly check";
    private const string AppId = "D20.SpaceDaddy";
    private const string LinkScheme = "spacedaddy";
    private const long GB = 1024L * 1024 * 1024;

    /// <summary>True when the app was opened by clicking its notification.</summary>
    public static bool IsFromNotification(IEnumerable<string> arguments) => arguments.Any(a => a.StartsWith(LinkScheme + ":", StringComparison.OrdinalIgnoreCase));

    public static async Task RunAsync()
    {
        var worries = new List<(int Rank, string Title, string Detail)>();
        var problems = new List<Exception>();
        var settings = Settings.Load();
        problems.AddRange(await OtherPcs.RefreshAsync(settings.Drives));
        foreach (var drive in settings.ReadyDrives().Where(d => !d.IsAway))
        {
            Snapshot now;
            Snapshot? before;
            try
            {
                before = Settings.Snapshots.Newest(drive.Root);
                now = await CheckAsync(drive.Root);
                Settings.Snapshots.Save(now);
            }
            catch (OtherPcException e) when (e.IsOff)
            {
                // Went to sleep part-way. That's normal for a PC, and tomorrow is soon enough.
                continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // One drive being full or unplugged mustn't stop the others from being checked.
                problems.Add(e);
                continue;
            }
            var outlook = Forecast.For(now.TotalBytes, now.FreeBytes, now.TakenAt, Settings.Snapshots.Readings(drive.Root), settings.LowGB);
            var biggest = before is null ? null : Growth.Grew(before, now).FirstOrDefault();
            var bigNight = biggest?.Bytes >= settings.GrewGB * GB;
            if (outlook.Mood == Mood.Fine && !bigNight) continue;

            var detail = biggest is null ? $"{Words.Size(now.FreeBytes)} free." : $"{biggest.Label} grew by {Words.Size(biggest.Bytes)}.";
            worries.Add(((int)outlook.Mood, $"{Words.Letter(drive.Root)} {Words.Describe(outlook).ToLowerInvariant()}", detail));
        }

        // One message at most, about the drive that matters most.
        if (worries.Count > 0 && settings.Notify) Tell(worries.MaxBy(w => w.Rank));
        if (problems.Count > 0) throw new AggregateException(problems);
    }

    /// <summary>Reads a drive. The caller saves the result.</summary>
    public static async Task<Snapshot> CheckAsync(string root, IProgress<ScanProgress>? progress = null, CancellationToken cancel = default)
    {
        if (OtherPc.Is(root)) return await OtherPcs.CheckAsync(root, progress, cancel);
        var drive = new DriveInfo(root);
        var tree = await Scanner.ScanAsync(drive.Name, progress, cancel);
        return await Task.Run(() => Snapshot.From(tree, drive.TotalSize, drive.TotalFreeSpace, DateTimeOffset.Now), cancel);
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
          <RegistrationInfo><Description>Notes how big folders are each night, so Space Daddy can show what grew. Never deletes anything.</Description></RegistrationInfo>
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
        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}")) key.SetValue("DisplayName", "Space Daddy");
        // Clicking the notification opens this kind of link, and Windows looks here for what to open it with.
        using (var link = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{LinkScheme}"))
        {
            link.SetValue("", "URL:Space Daddy");
            link.SetValue("URL Protocol", "");
            using var command = link.CreateSubKey(@"shell\open\command");
            command.SetValue("", $"\"{Environment.ProcessPath}\" \"%1\"");
        }

        var xml = new XmlDocument();
        xml.LoadXml($"<toast launch=\"{LinkScheme}:overview\" activationType=\"protocol\"><visual><binding template=\"ToastGeneric\"><text>{SecurityElement.Escape(worry.Title)}</text><text>{SecurityElement.Escape(worry.Detail)}</text></binding></visual><audio silent=\"true\"/></toast>");
        ToastNotificationManager.CreateToastNotifier(AppId).Show(new ToastNotification(xml));
    }
}
