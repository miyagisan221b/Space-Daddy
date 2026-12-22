using System.ComponentModel;
using System.Windows.Media;
using DiscoDaddy.Core;

namespace DiscoDaddy.App;

public sealed record DriveRow(string Root, string Name, string FreeText, double UsedPercent, string Verdict, Brush Colour)
{
    public string Spoken => $"{Name} {FreeText}. {Verdict}. Show on the map.";
}

public sealed record GrowthRow(Change Change, string Drive)
{
    public string Name => Change.Label;
    public string Text => $"+{Words.Size(Change.Bytes)}";
    public string Spoken => $"{Name} on {Drive} grew by {Words.Size(Change.Bytes)}. Show on the map.";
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
    public string Detail => $"{(Items.Count == 1 ? "1 folder" : $"{Items.Count} folders")}, last touched {Items.Max(i => i.LastTouched):d MMM} or earlier";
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
    // Muted, and dark enough for white labels to be readable on every one.
    private static readonly Color[] Blocks = [.. new[] { "#3F6FB5", "#8A5AA8", "#2A7873", "#A8553F", "#5B752B", "#A04774", "#50699A", "#87651C", "#37784A", "#7A5C4A", "#5B5FB0" }.Select(Parse)];

    public static Brush Rest { get; } = Make(Parse("#5E6470"));
    public static Brush Fine { get; } = Make(Parse("#3E9B6E"));
    public static Brush Watch { get; } = Make(Parse("#C98A1B"));
    public static Brush Act { get; } = Make(Parse("#D0573F"));

    public static Brush Block(int index) => Make(Blocks[index % Blocks.Length]);

    public static Brush For(Mood mood) => mood switch { Mood.Act => Act, Mood.Watch => Watch, _ => Fine };

    /// <summary>Only ever darker, so white labels keep their contrast.</summary>
    public static Brush Darker(Brush brush, double by)
    {
        var c = ((SolidColorBrush)brush).Color;
        return Make(Color.FromRgb((byte)(c.R * (1 - by)), (byte)(c.G * (1 - by)), (byte)(c.B * (1 - by))));
    }

    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Brush Make(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
}
