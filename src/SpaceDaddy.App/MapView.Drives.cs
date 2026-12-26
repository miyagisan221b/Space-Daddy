using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>The furthest out you can go: all your drives at once. With drives on several PCs, that's all the PCs, and then the drives of one.</summary>
public partial class MapView
{
    // Stands for this level in Back and Forward, where everything else is a path.
    private const string Everywhere = "";
    // Goes in front of a PC's name for the level that shows just that one. No path starts like this.
    private const string InPc = "pc:";
    private const string PcGlyph = "\uE977";
    private const double GettingLow = 88;
    private const double NearlyFull = 95;

    private bool _isOut;
    // Which PC you're looking at from outside its drives, or null for all of them.
    private string? _pc;
    private string[] _pcs = [];
    private bool _isListingDrives;
    private RadioButton? _picture;

    /// <summary>How the drives look right now. Made-up drives give their own answer.</summary>
    public Func<IReadOnlyList<string>, IReadOnlyList<DriveLook>> LookAtDrives { get; set; } = Drives.LookAt;

    public bool IsShowingDrives => _isOut;

    /// <summary>The PC being shown by itself, or null when it's all of them or you're in a drive.</summary>
    public string? CurrentPc => _isOut ? _pc : null;

    private bool HasPcs => _pcs.Length > 1;

    private string WhereNow => _isSystem ? InSystem : _isOut ? _pc is null ? Everywhere : InPc + _pc : _here?.Path ?? Everywhere;

    /// <summary>What Rescan reads: the folder you're in, or the drive you've picked when you're looking at all of them.</summary>
    private FolderNode? ToRescan => _isOut ? _picked?.Folder : _here;

    private void ConnectDrives()
    {
        Cosmos.Picked += Pick;
        Cosmos.Opened += Open;
        Cosmos.PcOpened += ShowPc;
        Cosmos.LeftPc += ShowAllDrives;
        Cosmos.Hovered += OnMapHover;
        Cosmos.Rushing += amount => Rushing?.Invoke(amount);
    }

    public void ShowAllDrives() => GoOut(null);

    /// <summary>Shows just the drives in one PC.</summary>
    public void ShowPc(string pc) => GoOut(pc);

    // From the top of a drive, the next step out is the PC it's in.
    private void LeaveDrive() => GoOut(HasPcs ? Pc.Of(Root) : null);

    private void GoOut(string? pc)
    {
        if (_isOut && !_isSystem && _pc == pc) return;
        if (_isOut || _here is not null)
        {
            _back.Push(WhereNow);
            _forward.Clear();
        }
        ComeOut(pc);
    }

    private void ComeOut(string? pc)
    {
        // Anything still loading shouldn't pull you back in.
        _turn++;
        var wasOut = _isOut;
        (_isOut, _isSystem, _pc) = (true, false, pc);
        HueChanged?.Invoke();
        _isListingDrives = false;
        _picked = null;
        if (Search.Text.Length > 0) Search.Clear();
        EmptyText.Text = "";
        ShowChips();
        ShowLayers();
        if (wasOut || ListChoice.IsChecked == true) Cosmos.GoTo(_pc);
        else Cosmos.ComeFrom(Root, _pc);
        // Shows where you came from.
        Pick(wasOut ? null : _rows.FirstOrDefault(r => r.Spot.Path is { } path && path.Equals(Root, StringComparison.OrdinalIgnoreCase))?.Spot);
        ShowSteps();
    }

    private void GoIn(string? root)
    {
        (_isOut, _isSystem) = (false, false);
        if (ListChoice.IsChecked != true) Cosmos.GoInto(root);
        ShowLayers();
        if (Cosmos.IsLeaving) ((UIElement)Map).BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.6)) { FillBehavior = FillBehavior.Stop });
    }

    private void ShowLayers()
    {
        var isList = ListChoice.IsChecked == true;
        ShowSystemLayer(isList);
        Chart.Visibility = !_isOut && ChartChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Galaxy.Visibility = !_isOut && GalaxyChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (_isOut && !_isSystem && !isList) Cosmos.Visibility = Visibility.Visible;
        else if (isList || _isSystem || !Cosmos.IsLeaving) Cosmos.Visibility = Visibility.Collapsed;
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
        var isGrouped = HasPcs && _pc is null;
        var rows = drives.Where(d => _pc is null || Pc.Of(d.Spot.Path) == _pc).Select(d => new FolderRow(d.Spot) { Group = isGrouped ? Pc.Name(Pc.Of(d.Spot.Path)) : "" }).ToList();
        // A PC came or went, so the headings have to as well.
        if (_rows.Any(r => r.Group.Length > 0) != isGrouped) _isListingDrives = false;
        _syncing = true;
        if (_isListingDrives) FolderRow.Sync(_rows, rows);
        else
        {
            _rows = new(rows);
            if (isGrouped) CollectionViewSource.GetDefaultView(_rows).GroupDescriptions.Add(new PropertyGroupDescription(nameof(FolderRow.Group)));
            List.ItemsSource = _rows;
        }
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
        // The PC's name is already on its ring and over the list.
        var name = !HasPcs || !OtherPc.Is(drive.Root) ? drive.Title : Words.Short(drive.Root);
        return new(name, drive.Used, drive.UsedPercent, Palette.HueOf(drive.Root), tree)
        {
            Where = IsBeingRead(drive.Root) ? "Reading now" : drive.IsAway ? $"{Words.Size(drive.Free)} free of {Words.Size(drive.Total)} last time" : $"{Words.Size(drive.Free)} free of {Words.Size(drive.Total)}",
            IsAway = drive.IsAway,
        };
    }

    private void DescribeDrives()
    {
        PickedName.Text = $"{(_pc is null ? HasPcs ? "All PCs" : "Your drives" : Pc.Name(_pc))}  {Words.Size(_rows.Sum(r => r.Spot.Bytes))} used";
        PickedPath.Text = ListChoice.IsChecked == true ? "Double-click one to go in."
            : HasPcs && _pc is null ? "Each ring is a PC. Click its name to see just its drives, or double-click a drive to go straight in."
            : "Bigger galaxy, bigger drive. The lit part is what's used. Scroll into one, or double-click it, to go in.";
        ShowButtons();
    }

    // Goes back to whichever picture you had, so that's the one you'll find inside a drive.
    private void OnUniverse(object sender, RoutedEventArgs e)
    {
        if (ListChoice.IsChecked == true) (_picture ?? ChartChoice).IsChecked = true;
    }

    /// <summary>A button for each PC when you're looking at all of them, and otherwise one for each drive in the PC you're in.</summary>
    private List<DriveChip> ChipsFor(IReadOnlyList<DriveLook> looks)
    {
        if (HasPcs && _isOut && _pc is null) return [.. _pcs.Select(pc => ChipFor(pc, [.. looks.Where(d => Pc.Of(d.Root) == pc)]))];
        var inside = !HasPcs || !_isOut && Root is null ? null : _isOut ? _pc : Pc.Of(Root);
        return [.. looks.Where(d => inside is null || Pc.Of(d.Root) == inside).Select(ChipFor)];
    }

    private DriveChip ChipFor(DriveLook d)
    {
        var name = !OtherPc.Is(d.Root) ? $"Drive {d.Root[..1]}" : HasPcs ? Words.Short(d.Root) : Words.Letter(d.Root);
        return new(d.Root, OtherPc.Is(d.Root) ? name.TrimStart('/')[..1].ToUpperInvariant() : d.Root[..1], name, IsBeingRead(d.Root) ? "Reading now" : d.IsAway ? "Not answering" : $"{Words.Size(d.Free)} free",
            d.UsedPercent, Palette.OfDrive(d.Root), FreeColour(d), !_isOut && d.Root.Equals(Root, StringComparison.OrdinalIgnoreCase));
    }

    private static DriveChip ChipFor(string pc, IReadOnlyList<DriveLook> drives)
    {
        var (isAway, low) = (drives.All(d => d.IsAway), drives.Where(d => d.UsedPercent > GettingLow).ToList());
        var note = isAway ? "Not answering" : low.Count == 0 ? Pc.Count(drives.Count) : $"{Pc.Count(drives.Count)}, {low.Count} low";
        return new(InPc + pc, PcGlyph, Pc.Name(pc), note, 100.0 * drives.Sum(d => d.Used) / Math.Max(1, drives.Sum(d => d.Total)), isAway ? Palette.Rest : pc == Pc.This ? Palette.Bright : Palette.Quiet,
            isAway || low.Count == 0 ? Palette.Quiet : FreeColour(low.MaxBy(d => d.UsedPercent)!), false);
    }

    private static Brush FreeColour(DriveLook d) => d.UsedPercent > NearlyFull ? Palette.Act : d.UsedPercent > GettingLow ? Palette.Watch : Palette.Quiet;

    private void ShowTrail()
    {
        AllDrivesButton.Content = HasPcs ? "All PCs" : "Your drives";
        var trail = new List<Crumb>();
        if (!_isOut)
            for (var n = _here; n is not null; n = n.Above) trail.Insert(0, new(n.Parent is null && OtherPc.Is(n.Name) ? HasPcs ? Words.Short(n.Name) : Words.Letter(n.Name) : n.Name, n, null));
        if (HasPcs && (_isOut ? _pc : _here is null ? null : Pc.Of(Root)) is { } pc) trail.Insert(0, new(Pc.Name(pc), null, pc));
        // Making them again for nothing would take the keyboard focus away.
        if (Crumbs.ItemsSource is not List<Crumb> shown || !shown.SequenceEqual(trail)) Crumbs.ItemsSource = trail;
    }

    private void OnAllDrives(object sender, RoutedEventArgs e) => ShowAllDrives();
}
