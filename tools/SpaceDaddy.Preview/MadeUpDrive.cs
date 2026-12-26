using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Preview;

/// <summary>A believable drive that belongs to nobody.</summary>
internal static class MadeUpDrive
{
    private const double GB = 1024d * 1024 * 1024;

    // Only the ends of each branch. The folders above them are added up.
    private static readonly (string Path, double Size)[] Ends =
    [
        (@"C:\Program Files (x86)\Steam\steamapps\common\Moon Farmer", 96), (@"C:\Program Files (x86)\Steam\steamapps\common\Kart Chaos 4", 61),
        (@"C:\Program Files (x86)\Steam\steamapps\common\Deep Harbour", 44), (@"C:\Program Files (x86)\Steam\steamapps\common\Tiny Trains", 12),
        (@"C:\Program Files (x86)\Microsoft", 8.2), (@"C:\Program Files (x86)\Google", 1.1),
        (@"C:\Users\Sam\Videos\Holiday", 74), (@"C:\Users\Sam\Videos\Screen recordings", 38), (@"C:\Users\Sam\Pictures\Camera roll", 52), (@"C:\Users\Sam\Pictures\Scans", 6),
        (@"C:\Users\Sam\Downloads\Installers", 17), (@"C:\Users\Sam\Downloads\Old zips", 9), (@"C:\Users\Sam\Documents\Invoices", 3.1), (@"C:\Users\Sam\Documents\Garden plans", 1.4),
        (@"C:\Users\Sam\AppData\Local\Browser cache", 14), (@"C:\Users\Sam\AppData\Local\Temp", 11), (@"C:\Users\Sam\AppData\Roaming\Music app", 8),
        (@"C:\Users\Sam\Music\Albums", 21), (@"C:\Users\Sam\Music\Podcasts", 7), (@"C:\Users\Public", 0.4),
        (@"C:\Projects\website\node_modules", 6.5), (@"C:\Projects\website\backups", 19), (@"C:\Projects\robot-arm\captures", 41), (@"C:\Projects\robot-arm\models", 13), (@"C:\Projects\recipes", 2.2),
        (@"C:\Program Files\Photo Studio", 14), (@"C:\Program Files\Office", 9.5), (@"C:\Program Files\Drawing Kit", 5.8), (@"C:\Program Files\Chat", 1.9),
        (@"C:\Windows\WinSxS", 13), (@"C:\Windows\System32", 11), (@"C:\Windows\Installer", 5), (@"C:\Windows\SysWOW64", 1.6),
        (@"C:\VMs\Linux box", 58), (@"C:\VMs\Test bench", 24),
        (@"C:\$Recycle.Bin\S-1\$R1", 12), (@"C:\$Recycle.Bin\S-1\$R2", 7), (@"C:\$Recycle.Bin\S-1\$R3", 3), (@"C:\$Recycle.Bin\S-1\$R4", 2),
        (@"C:\ProgramData\Package Cache", 5.2), (@"C:\ProgramData\Drivers", 3.4), (@"C:\ProgramData\Updates", 1.2), (@"C:\Drivers", 0.6),
    ];

    private static readonly (string Path, double Size)[] Files = [(@"C:\pagefile.sys", 16), (@"C:\hiberfil.sys", 12)];

    public static Snapshot Check { get; } = MakeCheck();

    public static DriveLook[] Looks { get; } =
    [
        Look(@"C:\", "Windows", 890, 118), Look(@"D:\", "Games", 1980, 1230), Look(@"E:\", "Photos", 512, 41), Look(@"V:\", "Backups", 7400, 2900),
    ];

    /// <summary>The same drives, with three more PCs. One of them is off.</summary>
    public static DriveLook[] LooksWithPcs { get; } =
    [
        .. Looks, Look(@"\\attic-pc\:", "", 480, 210), Look(@"\\attic-pc\:data", "", 3700, 900), Look(@"\\studio\:", "", 1900, 760), Look(@"\\media-box\:", "", 930, 340) with { IsAway = true },
    ];

    private static DriveLook Look(string root, string label, double total, double free) => new(root, label, (long)(total * GB), (long)(free * GB));

    private static Snapshot MakeCheck()
    {
        var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, size) in Ends)
            for (var at = path; at is not null; at = Path.GetDirectoryName(at)) Add(at, size);
        foreach (var (_, size) in Files) Add(@"C:\", size);
        var used = folders[@"C:\"];
        return new(@"C:\", DateTimeOffset.Now, used + (long)(118 * GB), (long)(118 * GB), folders, Files.ToDictionary(f => f.Path, f => (long)(f.Size * GB)));

        void Add(string path, double size) => folders[path] = folders.GetValueOrDefault(path) + (long)(size * GB);
    }
}
