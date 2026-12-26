using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>What has been turned on for CPU, GPU and memory. Until something is, other PCs aren't asked and nothing is saved.</summary>
/// <param name="On">Other PCs whose readings show in the System view.</param>
/// <param name="Kept">Other PCs that note their own history for us to collect.</param>
/// <param name="KeepsThisPc">Whether this PC's history is kept too, with the app closed.</param>
/// <param name="Folder">Where history goes. Null is the usual folder.</param>
public sealed record ReadingSettings(string[]? On = null, string[]? Kept = null, bool KeepsThisPc = false, string? Folder = null, int MinuteDays = KeepVitals.UsualMinuteDays, int HourDays = KeepVitals.UsualHourDays)
{
    public const int LongestDays = 36_500;

    public bool Shows(string pc) => pc.Length == 0 || Has(On, pc);

    public bool Keeps(string pc) => pc.Length == 0 ? KeepsThisPc : Has(Kept, pc);

    /// <summary>Whether the background recorder has anything to do.</summary>
    public bool KeepsAny() => KeepsThisPc || Kept is { Length: > 0 };

    public KeepVitals HowLong() => new(MinuteDays, HourDays);

    public ReadingSettings WithShown(string pc, bool isOn) => this with { On = With(On, pc, isOn) };

    public ReadingSettings WithKept(string pc, bool isOn) => pc.Length == 0 ? this with { KeepsThisPc = isOn } : this with { Kept = With(Kept, pc, isOn), On = isOn ? With(On, pc, true) : On };

    /// <summary>The same, with anything that makes no sense put right.</summary>
    public ReadingSettings Tidied() => this with
    {
        On = Names(On),
        Kept = Names(Kept),
        Folder = string.IsNullOrWhiteSpace(Folder) || !System.IO.Path.IsPathFullyQualified(Folder) ? null : Folder,
        MinuteDays = Math.Clamp(MinuteDays, KeepVitals.Forever, LongestDays),
        HourDays = Math.Clamp(HourDays, KeepVitals.Forever, LongestDays),
    };

    private static bool Has(string[]? pcs, string pc) => pcs?.Contains(pc, StringComparer.OrdinalIgnoreCase) == true;

    private static string[] With(string[]? pcs, string pc, bool isOn)
    {
        var others = (pcs ?? []).Where(p => !p.Equals(pc, StringComparison.OrdinalIgnoreCase));
        return [.. (isOn ? others.Append(pc) : others).Order(StringComparer.OrdinalIgnoreCase)];
    }

    // These end up on a command line.
    private static string[] Names(string[]? pcs) => [.. (pcs ?? []).Where(p => p is not null && OtherPc.IsName(p)).Distinct(StringComparer.OrdinalIgnoreCase)];
}
