using System.IO;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>A drive as Settings and the Add a drive menu show it.</summary>
/// <param name="IsHere">False when it's being watched but isn't plugged in, or its PC isn't answering.</param>
public sealed record DriveChoice(string Root, string Label, long Bytes, bool IsOn, bool IsHere = true)
{
    public string Title => Label.Length == 0 ? Words.Letter(Root) : $"{Words.Letter(Root)} {Label}";
    public string Detail => OtherPc.Is(Root) ? !IsHere ? "Not answering right now" : Bytes == 0 ? "On another PC" : Words.Size(Bytes) : !IsHere ? "Not plugged in right now" : Bytes == 0 ? "Network drive" : Bytes >= Settings.MediaDriveSize ? $"{Words.Size(Bytes)}. Big drives can take a while to read" : Words.Size(Bytes);
    public string Spoken => $"{Title}, {Detail}";
}

/// <summary>How full a drive is right now.</summary>
/// <param name="IsAway">It's in another PC that isn't answering, so this is how it was last time.</param>
public sealed record DriveLook(string Root, string Label, long Total, long Free, bool IsAway = false)
{
    public string Title => Label.Length == 0 ? Words.Letter(Root) : $"{Words.Letter(Root)} {Label}";
    public long Used => Total - Free;
    public double UsedPercent => 100.0 * Used / Math.Max(1, Total);
}

public static class Drives
{
    /// <summary>The ones that are here and can be read. The rest are left out.</summary>
    public static IReadOnlyList<DriveLook> LookAt(IReadOnlyList<string> roots) => [.. roots.Select(r => OtherPc.Is(r) ? OtherPcs.Known(r) : Try(new DriveInfo(r), d => new DriveLook(d.Name, d.VolumeLabel, d.TotalSize, d.TotalFreeSpace))).OfType<DriveLook>()];

    /// <summary>Every drive in or plugged into this PC, watched ones that are missing, and the ones found on other PCs. Network drives are left out: they're slow, and have no Recycle Bin.</summary>
    public static List<DriveChoice> All(IReadOnlyCollection<string> watched)
    {
        var here = DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable).Select(d => Look(d, watched)).OfType<DriveChoice>().ToList();
        var missing = watched.Where(w => !OtherPc.Is(w) && !here.Any(h => h.Root.Equals(w, StringComparison.OrdinalIgnoreCase))).Select(w => new DriveChoice(w, "", 0, true, new DriveInfo(w).IsReady));
        return [.. here.Concat(missing).Concat(OtherPcs.All(watched)).OrderBy(d => d.Root, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>"c", "C:" and "C:\" all mean the same drive. Null when it isn't one.</summary>
    public static string? Tidied(string? drive) => OtherPc.Is(drive?.Trim()) ? OtherPc.Tidied(drive!.Trim())
        : drive?.Trim() is { Length: > 0 } d && char.IsAsciiLetter(d[0]) && d[1..] is "" or ":" or @":\" or ":/" ? $@"{char.ToUpperInvariant(drive.Trim()[0])}:\" : null;

    private static DriveChoice? Look(DriveInfo drive, IReadOnlyCollection<string> watched) =>
        Try(drive, d => new DriveChoice(d.Name, d.VolumeLabel, d.TotalSize, watched.Contains(d.Name, StringComparer.OrdinalIgnoreCase)));

    private static T? Try<T>(DriveInfo drive, Func<DriveInfo, T> look) where T : class
    {
        try
        {
            return drive.IsReady ? look(drive) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Pulled out while we were looking, or locked by BitLocker.
            return null;
        }
    }
}
