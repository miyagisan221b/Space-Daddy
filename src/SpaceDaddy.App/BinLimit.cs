using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SpaceDaddy.App;

/// <summary>
/// The biggest thing a drive's Recycle Bin takes. Windows deletes anything bigger for good, and when it's asked to do that quietly it doesn't say so.
/// So this has to be checked before Windows gets anything.
/// </summary>
internal static class BinLimit
{
    private const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\";
    private const string Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
    private const int LongestName = 1024;

    // Something can grow a little between being measured and being moved.
    private const double Slack = 0.99;
    // What Windows gives a big drive when nobody has chosen.
    private const double UsualShare = 0.05;

    /// <returns>In bytes. 0 when there's no bin, or no way to be sure there is one.</returns>
    public static long Of(string path)
    {
        var root = new StringBuilder(LongestName);
        var volume = new StringBuilder(LongestName);
        if (!GetVolumePathName(path, root, LongestName) || !GetVolumeNameForVolumeMountPoint(root.ToString(), volume, LongestName)) return 0;
        var drive = new DriveInfo(root.ToString());
        if (drive.DriveType != DriveType.Fixed || Policy("NoRecycleFiles") is > 0) return 0;

        var name = volume.ToString();
        using var chosen = Registry.CurrentUser.OpenSubKey(Explorer + name[name.IndexOf('{')..(name.IndexOf('}') + 1)]);
        if (chosen?.GetValue("NukeOnDelete") is > 0) return 0;
        var most = chosen?.GetValue("MaxCapacity") is int megabytes ? (long)(uint)megabytes << 20 : drive.TotalSize * UsualShare;
        if (Policy("RecycleBinSize") is { } percent) most = Math.Min(most, drive.TotalSize * (percent / 100.0));
        return (long)(most * Slack);
    }

    private static int? Policy(string name) =>
        new[] { Registry.LocalMachine, Registry.CurrentUser }.Select(hive =>
        {
            using var key = hive.OpenSubKey(Policies);
            return key?.GetValue(name) as int?;
        }).FirstOrDefault(v => v is not null);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathName(string path, StringBuilder root, int length);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder name, int length);
}
