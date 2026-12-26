using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <param name="LowGB">Warn when a drive has less free space than this.</param>
/// <param name="GrewGB">Warn when something grows by this much overnight.</param>
/// <param name="Notify">Whether the nightly check may send a notification.</param>
public sealed record Settings(string[] Drives, KeepRule[] Rules, int LowGB = Forecast.UsualLowGB, int GrewGB = 20, bool Notify = true)
{
    public const int MostGB = 100_000;
    public const long MediaDriveSize = 8L * 1024 * 1024 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Set SPACE_DADDY_HOME to try things out without touching the real settings and history.</summary>
    public static string Home { get; } = Directory.CreateDirectory(Environment.GetEnvironmentVariable("SPACE_DADDY_HOME") is { Length: > 0 } other ? other
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Space Daddy")).FullName;

    public static string File { get; } = Path.Combine(Home, "settings.json");

    /// <summary>What to do about CPU, GPU and memory.</summary>
    public ReadingSettings Readings { get; init; } = new();

    public static SnapshotStore Snapshots { get; } = new(Path.Combine(Home, "snapshots"));

    /// <summary>Saves a check. False when it can't, most likely because the disk is full. What's on screen is still right.</summary>
    public static bool TrySave(Snapshot check)
    {
        try
        {
            Snapshots.Save(check);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Write(e);
            return false;
        }
    }

    public static Settings Load(string? file = null)
    {
        file ??= File;
        if (System.IO.File.Exists(file) && JsonSerializer.Deserialize<Settings>(Read(file), Json) is { } saved)
            return saved with
            {
                Drives = [.. (saved.Drives ?? []).Select(SpaceDaddy.App.Drives.Tidied).OfType<string>().Distinct()],
                Rules = saved.Rules ?? [],
                LowGB = Math.Clamp(saved.LowGB, 1, MostGB),
                GrewGB = Math.Clamp(saved.GrewGB, 1, MostGB),
                Readings = (saved.Readings ?? new()).Tidied(),
            };

        // Very large drives are media stores: slow to read and not what fills up overnight.
        var fresh = new Settings([.. DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true } && d.TotalSize < MediaDriveSize).Select(d => d.Name)], []);
        fresh.Save(file);
        return fresh;
    }

    // The recorder reads this every minute, and mustn't stop the app from saving at that moment.
    private static string Read(string file)
    {
        using var text = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return text.ReadToEnd();
    }

    public void Save(string? file = null)
    {
        file ??= File;
        // In two steps, so a crash halfway can't leave half a file.
        var half = file + ".new";
        System.IO.File.WriteAllText(half, JsonSerializer.Serialize(this, Json));
        System.IO.File.Move(half, file, true);
    }

    /// <summary>Adds, changes or removes one rule, keeping the others in order.</summary>
    /// <param name="old">The name it has now. Null for a new rule.</param>
    /// <param name="rule">Null to remove it.</param>
    public Settings WithRule(string? old, KeepRule? rule)
    {
        var rules = Rules.ToList();
        var at = old is null ? -1 : rules.FindIndex(r => r.Name == old);
        if (at >= 0) rules.RemoveAt(at);
        if (rule is not null) rules.Insert(at >= 0 ? at : rules.Count, rule);
        return this with { Rules = [.. rules] };
    }

    public Settings WithDrive(string root, bool isOn)
    {
        var others = Drives.Where(d => !d.Equals(root, StringComparison.OrdinalIgnoreCase));
        return this with { Drives = [.. (isOn ? others.Append(root) : others).Order(StringComparer.OrdinalIgnoreCase)] };
    }

    /// <summary>The watched drives that can be shown now. One in another PC counts even when that PC is off, because its last check can still be looked at.</summary>
    public IReadOnlyList<DriveLook> ReadyDrives() => SpaceDaddy.App.Drives.LookAt(Drives);
}
