using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SpaceDaddy.App;

/// <summary>Asking an AI tool on this PC what's worth cleaning up.</summary>
public partial class MapView
{
    /// <summary>The AI tools on this PC.</summary>
    public Func<IReadOnlyList<Adviser>> FindAdvisers { get; set; } = Advice.Find;

    /// <summary>Opens one of them to look at these. The time is when their sizes were read, or null when some never were.</summary>
    public Action<Adviser, IReadOnlyList<Spot>, DateTimeOffset?> AskAdviser { get; set; } = Advice.Ask;

    /// <summary>What a question would be about: whatever is picked, or the folder you're in.</summary>
    internal IReadOnlyList<Spot> Asked => IsMany ? Spot.Outermost(List.SelectedItems.OfType<FolderRow>().Select(r => r.Spot))
        : _picked is not null ? _picked.Path is null ? [] : [_picked]
        : _isOut || _here is null ? [] : [Spot.For(_here, _here.TotalBytes)];

    // It counts what's picked without making the list, because this is asked every time the pointer moves.
    private bool CanAsk => IsMany || (_picked is not null ? _picked.Path is not null : !_isOut && _here is not null);

    private void OnAskAi(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AskButton, Placement = PlacementMode.Top };
        FillAsk(menu);
        menu.IsOpen = true;
    }

    /// <summary>Puts each tool in a menu, or says how to get one.</summary>
    internal void FillAsk(ItemsControl menu)
    {
        menu.Items.Clear();
        foreach (var adviser in FindAdvisers())
        {
            var item = new MenuItem { Header = adviser.Name };
            item.Click += (_, _) => AskAiAsync(adviser).Go();
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Needs Claude Code, Codex or Agy on this PC", IsEnabled = false });
    }

    private async Task AskAiAsync(Adviser adviser)
    {
        var spots = new List<Spot>();
        DateTimeOffset? oldest = DateTimeOffset.MaxValue;
        foreach (var spot in Asked)
        {
            var root = Path.GetPathRoot(spot.Path) ?? spot.Path!;
            // From the zoomed-out view, it can be a drive you haven't gone into yet. Its last check is still on the disk.
            if (!_drives.TryGetValue(root, out var drive) && await Task.Run(() => Read(root)) is { } saved)
            {
                _drives.TryAdd(root, saved);
                drive = _drives[root];
            }
            spots.Add(drive is not null && spot.Folder is { Parent: null } ? spot with { Folder = drive.Tree } : spot);
            oldest = drive is null || oldest is null ? null : drive.Check.TakenAt < oldest ? drive.Check.TakenAt : oldest;
        }
        if (spots.Count == 0) return;
        try
        {
            AskAdviser(adviser, spots, oldest);
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Said?.Invoke($"{adviser.Name} wouldn't open. {e.Message}");
            return;
        }
        Said?.Invoke($"{adviser.Name} is opening in its own window to look at {(spots.Count == 1 ? spots[0].Name : $"{spots.Count} things")}. It gets names and sizes, and only looks.");
    }
}
