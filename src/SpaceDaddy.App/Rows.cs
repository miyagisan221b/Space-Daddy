using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

public sealed record DriveRow(string Root, string Name, string FreeText, double UsedPercent, string Verdict, Brush Colour)
{
    public Brush DriveColour => Palette.OfDrive(Root);
    public string Spoken => $"{Name} {FreeText}. {Verdict}. Show it.";
}

/// <summary>A drive you can pick for the chart of free space.</summary>
public sealed record HistoryChoice(string Root, string Name, bool IsOn);

/// <summary>One thing going on in the background, such as reading a drive or deleting a folder, with its own Stop.</summary>
/// <param name="drive">The drive being read. Empty for anything else.</param>
/// <param name="expected">How much there is to do, or 0 if nobody knows.</param>
public sealed class ScanRow(string drive, string what, long expected, bool canStop = true) : INotifyPropertyChanged
{
    private readonly CancellationTokenSource _stop = new();
    private readonly string _what = what;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Drive { get; } = drive;
    public bool IsReading => Drive.Length > 0;
    public bool CanStop { get; } = canStop;
    public CancellationToken Stopped => _stop.Token;
    public string Text { get; private set; } = what;
    public double Percent { get; private set; }

    /// <summary>The first time a drive is read, nobody knows how much is coming.</summary>
    public bool HasPercent => expected > 0;
    public string SpokenStop => $"Stop {char.ToLowerInvariant(_what[0])}{_what[1..]}";

    public void Report(ScanProgress so) => ReportDone(so.Files);

    public void ReportDone(long done)
    {
        // Measured against last time, so it can run over. Several readers report at once, so an older report can arrive late.
        if (HasPercent) Percent = Math.Clamp(100.0 * done / expected, Percent, 99);
        Text = HasPercent ? $"{_what}  {Math.Floor(Percent)}%" : $"{_what}  {done:N0} files so far";
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Stop() => _stop.Cancel();
}

public sealed record GrowthRow(Change Change, string Drive)
{
    public string Name => Change.Label;
    public string Text => $"+{Words.Size(Change.Bytes)}";
    public string Spoken => $"{Name} on {Drive} grew by {Words.Size(Change.Bytes)}. Show it.";
}

/// <summary>One line in the folder list. In the tree it knows how deep it is and whether it's open.</summary>
public sealed class FolderRow(Spot spot, int depth = 0, bool canOpen = false, bool isOpen = false) : INotifyPropertyChanged
{
    private bool _isOpen = isOpen;

    /// <summary>Turns one list into the other by changing as little as possible, so scrolling, focus and what's picked all stay.</summary>
    public static void Sync(ObservableCollection<FolderRow> rows, IReadOnlyList<FolderRow> wanted)
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = i;
            while (at < rows.Count && !rows[at].IsSame(wanted[i])) at++;
            if (at == rows.Count) rows.Insert(i, wanted[i]);
            else
            {
                if (at != i) rows.Move(at, i);
                rows[i].Update(wanted[i]);
            }
        }
        while (rows.Count > wanted.Count) rows.RemoveAt(rows.Count - 1);
    }

    private bool IsSame(FolderRow other) => Depth == other.Depth && (Spot.Path ?? Spot.Name).Equals(other.Spot.Path ?? other.Spot.Name, StringComparison.OrdinalIgnoreCase);

    private void Update(FolderRow newer)
    {
        if (Spot == newer.Spot && CanOpen == newer.CanOpen && _isOpen == newer._isOpen) return;
        (Spot, CanOpen, _isOpen) = (newer.Spot, newer.CanOpen, newer._isOpen);
        PropertyChanged?.Invoke(this, new(null));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Spot Spot { get; private set; } = spot;
    public int Depth { get; } = depth;

    /// <summary>The heading it goes under: the PC it's in, when there are several.</summary>
    public string Group { get; init; } = "";
    public bool CanOpen { get; private set; } = canOpen;
    public Thickness Indent => new(18 * Depth, 0, 0, 0);
    public double Share => Math.Clamp(Spot.Percent / 100, 0.004, 1);
    public string PercentText => Spot.Percent < 1 ? "under 1%" : $"{Spot.Percent:0}%";
    public string Arrow => !CanOpen ? "" : IsOpen ? "\uE70D" : "\uE76C";
    public string Spoken => $"{Spot.Spoken}{(Group.Length > 0 ? $", {Group}" : "")}{(CanOpen ? IsOpen ? ", open" : ", closed" : "")}";

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            _isOpen = value;
            PropertyChanged?.Invoke(this, new(null));
        }
    }
}

public sealed record RuleRow(KeepRule Rule)
{
    public string Name => Rule.Name;
    public string Detail => Rule.Problem() is { } problem ? $"Not in use. {problem}"
        : $"{(Rule.LooseFiles ? "Folders and files" : "Folders")}{(Rule.Match == KeepRule.Everything ? "" : $" named {Rule.Match}")} in {Rule.Folder}, kept for {(Rule.KeepDays == 1 ? "1 day" : $"{Rule.KeepDays} days")}";
    public string SpokenChange => $"Change the rule {Name}";
    public string SpokenRemove => $"Remove the rule {Name}";
}

/// <summary>Everything one rule found. One tick per rule keeps the list short.</summary>
public sealed class TidyRow(string rule, IReadOnlyList<Clearable> items) : INotifyPropertyChanged
{
    private bool _chosen = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<Clearable> Items { get; } = items;
    public string Name { get; } = rule;
    public long Bytes { get; } = items.Sum(i => i.Bytes);
    public string SizeText => Words.Size(Bytes);
    public string Detail => $"{Words.Count([.. Items])}, last touched {Items.Max(i => i.LastTouched):d MMM} or earlier";
    public IEnumerable<string> Folders => Items.Select(i => $"{FolderLabel.For(i.Path)}  ({Words.Size(i.Bytes)})");

    public bool Chosen
    {
        get => _chosen;
        set
        {
            _chosen = value;
            PropertyChanged?.Invoke(this, new(nameof(Chosen)));
        }
    }
}

public static class Palette
{
    private static readonly Dictionary<(int, int, int, int), Brush> Solids = [];

    // The style guide's colours, as hues.
    public const double Cyan = 193;
    public const double Violet = 266;
    public const double Amber = 29;
    public const double Teal = 165;
    public const double Gold = 43;

    // Every other drive takes one of these by its letter, so it always keeps the same one. None are gold, which marks what's picked.
    private static readonly double[] OtherDrives = [320, 222, 130, 95, 205, 285, 12];

    public static Brush Fine { get; } = Solid(Teal, 0.78, 0.51, 1);
    public static Brush Watch { get; } = Solid(Gold, 0.87, 0.64, 1);
    public static Brush Act { get; } = Solid(350, 0.9, 0.66, 1);
    public static Brush Rest { get; } = Solid(220, 0.12, 0.5, 1);
    public static Brush Bright { get; } = Solid(214, 0.75, 0.93, 1);
    public static Brush Quiet { get; } = Solid(219, 0.25, 0.71, 1);

    public static double HueOf(string drive) => OtherPc.Is(drive) ? OtherHue(drive) : char.ToUpperInvariant(drive.FirstOrDefault('C')) switch
    {
        'C' => Cyan,
        'D' => Violet,
        'E' => Amber,
        'V' => Teal,
        var letter => OtherDrives[letter % OtherDrives.Length],
    };

    // Goes by the PC's name. Any other drive in the same PC moves on from there, so it never matches the main one.
    private static double OtherHue(string drive)
    {
        var folder = OtherPc.PathThere(drive);
        return OtherDrives[(Sum(OtherPc.NameOf(drive)) + (folder == "/" ? 0 : 1 + Sum(folder) % (OtherDrives.Length - 1))) % OtherDrives.Length];

        static int Sum(string name) => name.Select((c, i) => char.ToLowerInvariant(c) * (i + 1)).Sum();
    }

    public static Brush OfDrive(string drive) => Solid(HueOf(drive), 0.95, 0.65, 1);

    public static Brush For(Mood mood) => mood switch { Mood.Act => Act, Mood.Watch => Watch, _ => Fine };

    public static Brush Solid(double hue, double saturation, double lightness, double alpha)
    {
        var key = ((int)hue, (int)(100 * saturation), (int)(100 * lightness), (int)(20 * alpha));
        if (Solids.TryGetValue(key, out var known)) return known;
        var brush = new SolidColorBrush(Hsl(hue, saturation, lightness, alpha));
        brush.Freeze();
        return Solids[key] = brush;
    }

    public static Color Hsl(double hue, double saturation, double lightness, double alpha = 1)
    {
        var a = saturation * Math.Min(lightness, 1 - lightness);
        return Color.FromArgb((byte)(255 * alpha), Part(0), Part(8), Part(4));

        byte Part(double n)
        {
            var k = (n + hue / 30) % 12;
            return (byte)(255 * (lightness - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))));
        }
    }
}
