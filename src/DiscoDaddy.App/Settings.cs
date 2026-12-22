using System.IO;
using System.Text.Json;
using DiscoDaddy.Core;

namespace DiscoDaddy.App;

public sealed record Settings(string[] Drives, KeepRule[] Rules)
{
    private const long MediaDriveSize = 8L * 1024 * 1024 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static string Home { get; } = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Disco Daddy")).FullName;

    public static string File { get; } = Path.Combine(Home, "settings.json");

    public static SnapshotStore Snapshots { get; } = new(Path.Combine(Home, "snapshots"));

    public static Settings Load()
    {
        if (System.IO.File.Exists(File) && JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(File), Json) is { } saved)
            return new(saved.Drives ?? [], saved.Rules ?? []);

        // Very large drives are media stores: slow to read and not what fills up overnight.
        var fresh = new Settings([.. DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true } && d.TotalSize < MediaDriveSize).Select(d => d.Name)], []);
        System.IO.File.WriteAllText(File, JsonSerializer.Serialize(fresh, Json));
        return fresh;
    }

    public IEnumerable<DriveInfo> ReadyDrives() => Drives.Select(d => new DriveInfo(d)).Where(d => d.IsReady);
}
