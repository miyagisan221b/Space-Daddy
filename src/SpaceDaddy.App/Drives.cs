using System.IO;

namespace SpaceDaddy.App;

/// <summary>A drive as Settings and the Add a drive menu show it.</summary>
/// <param name="IsHere">False when it's being watched but isn't plugged in.</param>
public sealed record DriveChoice(string Root, string Label, long Bytes, bool IsOn, bool IsHere = true)
{
    public string Title => Label.Length == 0 ? Words.Letter(Root) : $"{Words.Letter(Root)} {Label}";
    public string Detail => !IsHere ? "Not plugged in right now" : Bytes == 0 ? "Network drive" : Bytes >= Settings.MediaDriveSize ? $"{Words.Size(Bytes)}. Big drives can take a while to read" : Words.Size(Bytes);
    public string Spoken => $"{Title}, {Detail}";
}

public static class Drives
{
    /// <summary>Every drive in or plugged into this PC, plus watched ones that are missing. Network drives are left out: they're slow, and have no Recycle Bin.</summary>
    public static List<DriveChoice> All(IReadOnlyCollection<string> watched)
    {
        var here = DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable).Select(d => Look(d, watched)).OfType<DriveChoice>().ToList();
        var missing = watched.Where(w => !here.Any(h => h.Root.Equals(w, StringComparison.OrdinalIgnoreCase))).Select(w => new DriveChoice(w, "", 0, true, new DriveInfo(w).IsReady));
        return [.. here.Concat(missing).OrderBy(d => d.Root, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>"c", "C:" and "C:\" all mean the same drive. Null when it isn't one.</summary>
    public static string? Tidied(string? drive) =>
        drive?.Trim() is { Length: > 0 } d && char.IsAsciiLetter(d[0]) && d[1..] is "" or ":" or @":\" or ":/" ? $@"{char.ToUpperInvariant(drive.Trim()[0])}:\" : null;

    private static DriveChoice? Look(DriveInfo drive, IReadOnlyCollection<string> watched)
    {
        try
        {
            return drive.IsReady ? new(drive.Name, drive.VolumeLabel, drive.TotalSize, watched.Contains(drive.Name, StringComparer.OrdinalIgnoreCase)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Pulled out while we were looking, or locked by BitLocker.
            return null;
        }
    }
}
