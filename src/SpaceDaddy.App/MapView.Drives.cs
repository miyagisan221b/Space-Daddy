using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>The furthest out you can go: all your drives at once.</summary>
public partial class MapView
{
    // Stands for this level in Back and Forward, where everything else is a path.
    private const string Everywhere = "";

    private bool _isOut;
    private bool _isListingDrives;
    private RadioButton? _picture;

    /// <summary>How the drives look right now. Made-up drives give their own answer.</summary>
    public Func<IReadOnlyList<string>, IReadOnlyList<DriveLook>> LookAtDrives { get; set; } = Drives.LookAt;

    public bool IsShowingDrives => _isOut;

    private string WhereNow => _isOut ? Everywhere : _here?.Path ?? Everywhere;

    /// <summary>What Rescan reads: the folder you're in, or the drive you've picked when you're looking at all of them.</summary>
    private FolderNode? ToRescan => _isOut ? _picked?.Folder : _here;

    private void ConnectDrives()
    {
        Cosmos.Picked += Pick;
        Cosmos.Opened += Open;
        Cosmos.Hovered += OnMapHover;
        Cosmos.Rushing += amount => Rushing?.Invoke(amount);
    }

    public void ShowAllDrives()
    {
        if (_isOut) return;
        if (_here is not null)
        {
            _back.Push(_here.Path);
            _forward.Clear();
        }
        ComeOut();
    }

    private void ComeOut()
    {
        // Anything still loading shouldn't pull you back in.
        _turn++;
        _isOut = true;
        HueChanged?.Invoke();
        _isListingDrives = false;
        _picked = null;
        if (Search.Text.Length > 0) Search.Clear();
        EmptyText.Text = "";
        Crumbs.ItemsSource = null;
        ShowChips();
        ShowLayers();
        if (ListChoice.IsChecked != true) Cosmos.ComeFrom(Root);
        // Shows where you came from.
        Pick(_rows.FirstOrDefault(r => r.Spot.Path is { } path && path.Equals(Root, StringComparison.OrdinalIgnoreCase))?.Spot);
        ShowSteps();
    }

    private void GoIn(string? root)
    {
        _isOut = false;
        if (ListChoice.IsChecked != true) Cosmos.GoInto(root);
        ShowLayers();
        if (Cosmos.IsLeaving) ((UIElement)Map).BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.6)) { FillBehavior = FillBehavior.Stop });
    }

    private void ShowLayers()
    {
        var isList = ListChoice.IsChecked == true;
        Chart.Visibility = !_isOut && ChartChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Galaxy.Visibility = !_isOut && GalaxyChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (_isOut && !isList) Cosmos.Visibility = Visibility.Visible;
        else if (isList || !Cosmos.IsLeaving) Cosmos.Visibility = Visibility.Collapsed;
        // Out here there's only one picture, so there's nothing to choose between but that and the list.
        ChartChoice.Visibility = GalaxyChoice.Visibility = _isOut ? Visibility.Collapsed : Visibility.Visible;
        UniverseChoice.Visibility = _isOut ? Visibility.Visible : Visibility.Collapsed;
        UniverseChoice.IsChecked = !isList;
        // These look inside one drive.
        SearchBox.Visibility = ListKinds.Visibility = _isOut ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowDrives(IReadOnlyList<DriveLook> looks)
    {
        var drives = looks.Select(d => (Spot: SpotOf(d), d.Total)).ToList();
        Cosmos.Show(drives);
        var rows = drives.Select(d => new FolderRow(d.Spot)).ToList();
        _syncing = true;
        if (_isListingDrives) FolderRow.Sync(_rows, rows);
        else List.ItemsSource = _rows = new(rows);
        _syncing = false;
        _isListingDrives = true;
        // The next drive you go into has to fill the list again, even if it's the one you came from.
        _listed = null;
        ListNote.Visibility = Visibility.Collapsed;
        if (_picked?.Path is { } path) _picked = rows.FirstOrDefault(r => r.Spot.Path == path)?.Spot;
        if (!_isHovering) Describe(_picked);
    }

    private Spot SpotOf(DriveLook drive)
    {
        // One that hasn't been opened yet has nothing inside to show, but it still needs a path.
        var tree = _drives.TryGetValue(drive.Root, out var known) ? known.Tree : new FolderNode(drive.Root, null);
        return new(drive.Title, drive.Used, drive.UsedPercent, Palette.HueOf(drive.Root), tree)
        {
            Where = IsBeingRead(drive.Root) ? "Reading now" : drive.IsAway ? $"Not answering. Last time: {Words.Size(drive.Free)} free of {Words.Size(drive.Total)}" : $"{Words.Size(drive.Free)} free of {Words.Size(drive.Total)}",
        };
    }

    private void DescribeDrives()
    {
        PickedName.Text = $"Your drives  {Words.Size(_rows.Sum(r => r.Spot.Bytes))} used";
        PickedPath.Text = ListChoice.IsChecked == true ? "Double-click one to go in."
            : "Bigger galaxy, bigger drive. The lit part is what's used. Scroll into one, or double-click it, to go in.";
        ShowButtons();
    }

    // Goes back to whichever picture you had, so that's the one you'll find inside a drive.
    private void OnUniverse(object sender, RoutedEventArgs e)
    {
        if (ListChoice.IsChecked == true) (_picture ?? ChartChoice).IsChecked = true;
    }

    private void OnAllDrives(object sender, RoutedEventArgs e) => ShowAllDrives();
}
