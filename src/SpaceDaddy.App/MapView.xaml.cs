using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>A button along the top for a drive, or for a whole PC.</summary>
public sealed record DriveChip(string Root, string Letter, string Name, string FreeText, double UsedPercent, Brush Colour, Brush FreeColour, bool IsHere)
{
    public string Spoken => $"{Name}: {FreeText}";
}

/// <summary>One step of the path to where you are.</summary>
/// <param name="Folder">Null when this step is a whole PC.</param>
public sealed record Crumb(string Name, FolderNode? Folder, string? Pc);

public partial class MapView : UserControl
{
    private const int LongestList = 200;
    private const int NamesToAsk = 6;
    private const long HiddenWorthShowing = 1024L * 1024 * 1024;
    private const double PanelWidth = 372;
    private static readonly TimeSpan OneNight = TimeSpan.FromHours(20);

    private sealed record Drive(Snapshot Check, FolderNode Tree);

    private static Task<Drive?>? _early;

    private readonly HashSet<string> _openFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Drive> _drives = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (FolderNode? Folder, BigFile? File)> _takenOut = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private string[] _roots = [];
    private FolderNode? _here;
    private Snapshot? _listed;
    private ObservableCollection<FolderRow> _rows = [];
    private Spot? _picked;
    // Set when several are picked in the list: the ones that can be moved, and how many were picked in all.
    private IReadOnlyList<Spot> _many = [];
    private int _manyPicked;
    private ILookup<string, Spot> _filesByKind = Array.Empty<Spot>().ToLookup(s => "");
    private IReadOnlyList<DriveChoice> _spareDrives = [];
    private IReadOnlyList<string> _beingRead = [];
    private readonly HashSet<string> _leaving = new(StringComparer.OrdinalIgnoreCase);
    private int _turn;
    private bool _syncing;

    public MapView()
    {
        InitializeComponent();
        _pulse.Tick += (_, _) => CatchUpAsync().Go();
        foreach (var map in new ISkyMap[] { Chart, Galaxy })
        {
            map.Picked += Pick;
            map.Opened += Open;
            map.Arrived += folder => Visit(folder);
            map.LeftDrive += LeaveDrive;
            map.Hovered += OnMapHover;
            map.Rushing += amount => Rushing?.Invoke(amount);
        }
        ConnectDrives();
        ConnectSystem();
        _typing.Tick += (_, _) =>
        {
            _typing.Stop();
            FillList();
        };
        Describe(null);
    }

    private void OnMapHover(Spot? spot)
    {
        _isHovering = spot is not null;
        Describe(spot ?? _picked);
    }

    /// <summary>Runs a scan in the background: which drive, what to call it, and how many files to expect, or 0 if nobody knows. Null when stopped, or when that drive is already being read.</summary>
    public Func<string, string, long, Func<IProgress<ScanProgress>, CancellationToken, Task<Snapshot?>>, Task<Snapshot?>> RunScan { get; set; } = (_, _, _, _) => Task.FromResult<Snapshot?>(null);

    /// <summary>Asks before something goes to the Recycle Bin.</summary>
    public Func<Question, Task<bool>> Ask { get; set; } = _ => Task.FromResult(false);

    public event Action? Changed;

    /// <summary>A drive was picked from the Add a drive menu.</summary>
    public event Action<string>? DriveWanted;

    public event Action? SettingsWanted;

    /// <summary>Someone wants to add a drive that's in another PC.</summary>
    public event Action? OtherPcWanted;

    /// <summary>A drive was read for the first time while you were looking at something else.</summary>
    public event Action<string>? Ready;

    /// <summary>Someone wants to see a drive that has never been read before, and it isn't finished.</summary>
    public event Action<string>? StillReading;

    /// <summary>The drives being read right now.</summary>
    public IReadOnlyList<string> BeingRead
    {
        get => _beingRead;
        set
        {
            _beingRead = value;
            ShowChips();
            ShowRescan();
        }
    }

    /// <summary>Something went to the Recycle Bin: its name, its size, and what can be put back.</summary>
    public event Action<string, long, IReadOnlyList<Binned>>? Moved;

    /// <summary>Something to tell people that needs nothing from them.</summary>
    public event Action<string>? Said;

    /// <summary>The bin can't take something. The action deletes it for good instead, after asking.</summary>
    public event Action<string, Func<Task>>? WontFit;

    /// <summary>Runs something slow in the background: what to call it, how much there is to do or 0, and the work.</summary>
    public Func<string, long, Func<IProgress<long>, CancellationToken, Task>, Task> RunJob { get; set; } = (_, _, work) => work(new Progress<long>(), default);

    /// <summary>A rule is wanted for the folders inside this one.</summary>
    public event Action<string>? RuleWanted;

    public event Action<double>? Rushing;

    /// <summary>You went into a drive, or out of one.</summary>
    public event Action? HueChanged;

    private ISkyMap Map => GalaxyChoice.IsChecked == true ? Galaxy : Chart;

    private bool IsTree => FolderList.IsChecked == true && !IsSearch;

    private bool IsKinds => KindList.IsChecked == true && !IsSearch;

    private bool IsSearch => Search.Text.Trim().Length > 0;

    private bool IsMany => _manyPicked > 1;

    private IReadOnlyList<Spot> Movable => _isOut ? [] : [.. (IsMany ? _many : _picked is { IsProtected: false } one ? [one] : []).Where(s => s.Path is { } path && !_leaving.Contains(path))];

    private string? Root => _here is null ? null : Path.GetPathRoot(_here.Path);

    public string? CurrentFolder => _here?.Path;

    /// <summary>The colour of the drive you're in, or null when you're not in one.</summary>
    public double? Hue => _isOut || Root is not { } root ? null : Palette.HueOf(root);

    /// <summary>Which picture is showing: Chart, Galaxy or List.</summary>
    public string CurrentView
    {
        get => ListChoice.IsChecked == true ? "List" : GalaxyChoice.IsChecked == true ? "Galaxy" : "Chart";
        set => (value switch { "List" => ListChoice, "Galaxy" => GalaxyChoice, _ => ChartChoice }).IsChecked = true;
    }

    /// <summary>Starts reading the saved check that will show first, before there is a window to show it in.</summary>
    public static void ReadEarly() => _early = Task.Run(() => File.Exists(Settings.File) && FirstToShow([.. Settings.Load().ReadyDrives().Select(d => d.Root)], Place.Load()?.Folder) is { } first ? Read(Path.GetPathRoot(first) ?? first) : null);

    private static Drive? Read(string root) => Settings.Snapshots.Newest(root) is { } saved ? new(saved, saved.ToTree()) : null;

    /// <summary>Where you left off, if that drive is still here. Otherwise the first drive.</summary>
    internal static string? FirstToShow(IReadOnlyList<string> roots, string? lastFolder) =>
        lastFolder is not null && roots.Contains(Path.GetPathRoot(lastFolder), StringComparer.OrdinalIgnoreCase) ? lastFolder : roots.FirstOrDefault();

    public async Task StartAsync(IEnumerable<string> roots, string? lastFolder = null)
    {
        _roots = [.. roots];
        ShowChips();
        if (FirstToShow(_roots, lastFolder) is { } first) await GoToAsync(first);
    }

    /// <summary>Drives were added, removed, plugged in or pulled out.</summary>
    public async Task UseDrivesAsync(IReadOnlyList<string> roots, IReadOnlyList<DriveChoice> spare)
    {
        _spareDrives = spare;
        if (roots.SequenceEqual(_roots, StringComparer.OrdinalIgnoreCase)) return;
        _roots = [.. roots];
        ShowChips();
        if (Root is null || _roots.Length == 0 || _roots.Contains(Root, StringComparer.OrdinalIgnoreCase)) return;
        _back.Clear();
        _forward.Clear();
        ShowSteps();
        if (!_isOut) await GoToAsync(_roots[0]);
    }

    /// <summary>A newer check of a whole drive, from anywhere in the app.</summary>
    public void Use(Snapshot check) => Use(new Drive(check, check.ToTree()));

    private void Use(Drive drive)
    {
        var root = drive.Check.Drive;
        _drives[root] = drive;
        TakeOutGone(root);
        if (_here is null || !root.Equals(Root, StringComparison.OrdinalIgnoreCase))
        {
            ShowChips();
            return;
        }
        ShowAgain(root, _here.Path);
    }

    // Keeps the same place and the same thing picked. Only the numbers should change.
    private void ShowAgain(string root, string path)
    {
        var picked = _picked?.Path;
        var here = _drives[root].Tree.Nearest(path).Outer;
        if (_isOut)
        {
            _here = here;
            ShowChips();
            return;
        }
        Show(here, picked is null ? null : Find(_drives[root], here, picked));
    }

    private static Spot? Find(Drive drive, FolderNode here, string path) => Spot.Inside(here).FirstOrDefault(s => path.Equals(s.Path, StringComparison.OrdinalIgnoreCase)) ?? Spot.At(drive.Tree, path);

    public async Task GoToAsync(string path)
    {
        var root = Path.GetPathRoot(path) ?? path;
        var turn = ++_turn;
        if (!await PrepareAsync(root))
        {
            // The one that was clicked isn't the one on show.
            ShowChips();
            if (_here is not null || _isOut) StillReading?.Invoke(root);
            return;
        }
        // Something else was picked while this was loading.
        if (turn != _turn) return;
        var node = _drives[root].Tree.Nearest(path).Outer;
        if (node.HasInside || node.Above is null) Visit(node);
        else Visit(node.Above, Spot.For(node, node.Above.TotalBytes));
    }

    /// <summary>True when a drive can be shown now. If it has never been read, that starts in the background.</summary>
    public async Task<bool> PrepareAsync(string root)
    {
        if (_drives.ContainsKey(root)) return true;
        var early = _early;
        _early = null;
        var saved = early is { IsFaulted: false } && await early is { } ready && ready.Check.Drive.Equals(root, StringComparison.OrdinalIgnoreCase) ? ready : await Task.Run(() => Read(root));
        if (saved is not null)
        {
            // A scan may have finished in the meantime, and that one is newer.
            _drives.TryAdd(root, saved);
            return true;
        }
        if (!IsBeingRead(root)) ReadFirstTimeAsync(root).Go();
        return false;
    }

    private async Task ReadFirstTimeAsync(string root)
    {
        if (_here is null && !_isOut) EmptyText.Text = $"Reading {Words.Letter(root)} for the first time.\nAfter this it opens straight away.";
        var isRead = await ReadDriveAsync(root);
        // Never moves you away from what you're looking at.
        if (_here is not null || _isOut)
        {
            if (isRead) Ready?.Invoke(root);
        }
        else if (isRead) await GoToAsync(root);
        else if (_beingRead.Count == 0) EmptyText.Text = "Pick a drive above to start.";
    }

    /// <summary>Reads a whole drive again in the background. False when stopped, or already being read.</summary>
    public async Task<bool> ReadDriveAsync(string root)
    {
        var last = _drives.TryGetValue(root, out var known) ? known.Check : IsBeingRead(root) ? null : await Task.Run(() => Settings.Snapshots.Newest(root));
        Snapshot? check;
        try
        {
            check = await RunScan(root, $"Reading {Words.Letter(root)}", last?.FileCount ?? 0, async (progress, cancel) => await NightWatch.CheckAsync(root, progress, cancel));
        }
        catch (OtherPcException e)
        {
            // Other PCs get switched off all the time. What was known about it is still there to look at.
            ShowChips();
            Said?.Invoke(e.Message);
            return false;
        }
        if (check is null) return false;
        Use(new Drive(check, await Task.Run(check.ToTree)));
        Changed?.Invoke();
        return true;
    }

    private bool IsBeingRead(string? root) => root is not null && _beingRead.Contains(root, StringComparer.OrdinalIgnoreCase);

    // ---- Moving around ----

    private void Visit(FolderNode node, Spot? pick = null)
    {
        if (_here is not null && WhereNow != node.Path)
        {
            _back.Push(WhereNow);
            _forward.Clear();
        }
        Show(node, pick);
    }

    private void Show(FolderNode node, Spot? pick = null)
    {
        _here = node;
        if (_isOut) GoIn(Root);
        HueChanged?.Invoke();
        _drawn = Shape(node);
        WatchHere();
        EmptyText.Text = node.TotalBytes == 0 ? "This folder is empty." : "";
        Map.GoTo(node);
        if (Root is not null && _drives.TryGetValue(Root, out var drive) && drive.Check != _listed) FillList();
        Pick(pick);
        if (pick is null) Reveal(node);
        ShowSteps();
        ShowRescan();
        ShowChips();
    }

    private void ShowSteps()
    {
        BackButton.IsEnabled = _back.Count > 0;
        ForwardButton.IsEnabled = _forward.Count > 0;
        UpButton.IsEnabled = _isOut ? _pc is not null : _here is not null;
    }

    private void ShowRescan()
    {
        var isReading = IsBeingRead(_isOut ? _picked?.Path : Root);
        RescanButton.IsEnabled = !isReading && (!_isOut || _picked is not null);
        // Another PC reads a whole drive quickly enough that there's no need for less.
        RescanButton.Content = isReading ? "Reading" : _isOut || _here?.Above is null || OtherPc.Is(Root) ? "Rescan drive" : "Rescan this folder";
    }

    public void ShowChips()
    {
        var looks = LookAtDrives(_roots);
        // This PC comes first, and the rest keep the order of the list.
        _pcs = [.. looks.Select(d => Pc.Of(d.Root)).Distinct().OrderBy(pc => pc != Pc.This)];
        looks = [.. looks.OrderBy(d => Array.IndexOf(_pcs, Pc.Of(d.Root)))];
        // Its last drive went, or it's the only one left.
        if (_isOut && !_isSystem && _pc is not null && (!HasPcs || !_pcs.Contains(_pc)))
        {
            _pc = null;
            Cosmos.GoTo(null);
            ShowSteps();
        }
        var chips = ChipsFor(looks);
        // Making them again for nothing would take the keyboard focus away.
        if (DriveChips.ItemsSource is not List<DriveChip> shown || !shown.SequenceEqual(chips)) DriveChips.ItemsSource = chips;
        ShowTrail();
        if (_isOut) ShowDrives(looks);
        Live.Use([.. _pcs.Select(pc => (pc, pc == Pc.This ? "" : OtherPc.NameOf(looks.First(d => Pc.Of(d.Root) == pc).Root), looks.Count(d => Pc.Of(d.Root) == pc)))], Readings.On ?? []);
    }

    private void Open(Spot spot)
    {
        if (_isOut)
        {
            if (spot.Path is { } root) GoToAsync(root).Go();
        }
        else if (spot.Folder is { HasInside: true } folder) Visit(folder.Outer);
        else if (spot.File is not null) ShowInExplorer(spot);
    }

    private void GoUp()
    {
        // There's nothing above this, and it isn't a step on the way out of a drive.
        if (_isSystem) return;
        if (_isOut) ShowAllDrives();
        else if (_here?.Above is { } above) Visit(above);
        else LeaveDrive();
    }

    private void Step(Stack<string> from, Stack<string> to)
    {
        if (!from.TryPop(out var path)) return;
        if (path == InSystem)
        {
            to.Push(WhereNow);
            ComeToSystem();
            return;
        }
        if (path == Everywhere || path.StartsWith(InPc, StringComparison.Ordinal))
        {
            to.Push(WhereNow);
            ComeOut(path == Everywhere ? null : path[InPc.Length..]);
            return;
        }
        if (!_drives.TryGetValue(Path.GetPathRoot(path) ?? path, out var drive)) return;
        to.Push(WhereNow);
        Show(drive.Tree.Nearest(path).Outer);
    }

    // ---- The list ----

    private void FillList()
    {
        if (_isOut || _here is null || Root is null || !_drives.TryGetValue(Root, out var drive)) return;
        _isListingDrives = false;
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _listed = drive.Check;
        var (rows, note) = RowsFor(drive);
        _rows = new(rows);
        _syncing = true;
        List.ItemsSource = _rows;
        _syncing = false;
        ListNote.Text = note;
        ListNote.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private (IEnumerable<FolderRow> Rows, string? Note) RowsFor(Drive drive)
    {
        var words = Search.Text.Trim();
        var letter = Words.Letter(drive.Check.Drive);
        string? note = null;
        List<Spot> spots = [];
        if (words.Length > 0)
        {
            var folders = drive.Tree.Everything().Where(f => f.Parent is not null && Matches(f.Name)).Select(f => Spot.For(f, drive.Tree.TotalBytes));
            var files = drive.Tree.Everything().SelectMany(f => f.BigFiles.Where(b => Matches(b.Name)).Select(b => Spot.For(f, b, drive.Tree.TotalBytes)));
            spots = [.. folders.Concat(files).OrderByDescending(s => s.Bytes).Take(LongestList)];
            note = spots.Count == 0 ? $"Nothing over 20 MB on {letter} matches." : $"On all of {letter}, biggest first.";
        }
        else if (FileList.IsChecked == true)
        {
            spots = [.. drive.Tree.Everything().SelectMany(f => f.BigFiles.Select(b => Spot.For(f, b, drive.Tree.TotalBytes))).OrderByDescending(s => s.Bytes).Take(LongestList)];
            note = drive.Check.Files is null ? "Rescan the drive once to see its big files." : spots.Count == 0 ? $"No files over 20 MB on {letter}." : $"On all of {letter}, biggest first.";
        }
        else if (GrewList.IsChecked == true)
        {
            (spots, note) = Grew(drive);
        }
        else if (IsKinds)
        {
            _filesByKind = drive.Tree.Everything().SelectMany(f => f.BigFiles.Select(b => Spot.For(f, b, drive.Tree.TotalBytes))).OrderByDescending(s => s.Bytes).ToLookup(s => Kinds.Of(s.Name));
            note = drive.Check.Kinds is null ? "Rescan the drive once to see this." : $"On all of {letter} when it was last read. Open one to see its biggest files.";
        }

        return (IsTree ? TreeRows(drive.Tree, 0).Concat(Hidden(drive.Check)) : IsKinds ? KindRows(drive.Check) : spots.Select(s => new FolderRow(s)), note);

        bool Matches(string name) => name.Contains(words, StringComparison.CurrentCultureIgnoreCase);
    }

    private IEnumerable<FolderRow> TreeRows(FolderNode folder, int depth) => Spot.Inside(folder.Contents).SelectMany(spot =>
    {
        var inside = spot.Folder is { HasInside: true } f ? f : null;
        var isOpen = inside is not null && _openFolders.Contains(inside.Path);
        var row = new FolderRow(spot, depth, inside is not null, isOpen);
        return isOpen && inside is not null ? TreeRows(inside, depth + 1).Prepend(row) : [row];
    });

    private IEnumerable<FolderRow> KindRows(Snapshot check)
    {
        var kinds = check.Kinds ?? [];
        var total = kinds.Values.Sum();
        return kinds.Where(k => k.Value > 0).OrderBy(k => k.Key == Kinds.Other).ThenByDescending(k => k.Value).SelectMany(k =>
        {
            var row = new FolderRow(Spot.For(k.Key, k.Value, total), 0, _filesByKind.Contains(k.Key), _filesByKind.Contains(k.Key) && _openFolders.Contains(k.Key));
            return row.IsOpen ? Inner(row).Prepend(row) : [row];
        });
    }

    private IEnumerable<FolderRow> Inner(FolderRow row) => row.Spot.Kind is { } kind ? _filesByKind[kind].Take(LongestList).Select(s => new FolderRow(s, row.Depth + 1))
        : row.Spot.Folder is { } folder ? TreeRows(folder, row.Depth + 1) : [];

    private static IEnumerable<FolderRow> Hidden(Snapshot check)
    {
        var hidden = check.TotalBytes - check.FreeBytes - check.Folders.GetValueOrDefault(check.Drive);
        return hidden >= HiddenWorthShowing ? [new FolderRow(OtherPc.Is(check.Drive) ? new("Can't be read", hidden, 100.0 * hidden / check.TotalBytes, 0) { Where = $"Needs admin rights on {OtherPc.NameOf(check.Drive)}" }
            : new("Hidden by Windows", hidden, 100.0 * hidden / check.TotalBytes, 0) { Where = "Needs admin rights to read" })] : [];
    }

    private void Toggle(FolderRow row)
    {
        var at = _rows.IndexOf(row);
        if (at < 0 || !row.CanOpen || (row.Spot.Kind ?? row.Spot.Folder?.Path) is not { } key) return;
        row.IsOpen = !row.IsOpen;
        if (row.IsOpen)
        {
            _openFolders.Add(key);
            foreach (var inside in Inner(row).ToList()) _rows.Insert(++at, inside);
            return;
        }
        _openFolders.Remove(key);
        while (at + 1 < _rows.Count && _rows[at + 1].Depth > row.Depth) _rows.RemoveAt(at + 1);
    }

    // Opens the tree down to this folder, so the list always shows where you are.
    private void Reveal(FolderNode node)
    {
        if (!IsTree) return;
        var trail = new List<FolderNode>();
        for (var n = node; n?.Above is not null; n = n.Above) trail.Insert(0, n);
        FolderRow? row = null;
        foreach (var step in trail)
        {
            row = _rows.FirstOrDefault(r => r.Spot.Folder == step);
            if (row is null) return;
            if (row is { CanOpen: true, IsOpen: false } && step != trail[^1]) Toggle(row);
        }
        Select(row);
    }

    private void Select(FolderRow? row)
    {
        _syncing = true;
        // Otherwise the others stay picked when this one already was.
        if (List.SelectedItems.Count > 1) List.UnselectAll();
        List.SelectedItem = row;
        if (row is not null) List.ScrollIntoView(row);
        _syncing = false;
    }

    private static (List<Spot> Spots, string Note) Grew(Drive drive)
    {
        if (Settings.Snapshots.Before(drive.Check.Drive, OneNight) is not { } before) return ([], "This needs two checks to compare. Come back tomorrow.");

        var grew = Growth.Grew(before, drive.Check).Select(c =>
        {
            var node = drive.Tree.Nearest(c.Path);
            return Spot.For(node, drive.Tree.TotalBytes) with { SizeText = $"+{Words.Size(c.Bytes)}" };
        }).ToList();
        return (grew, grew.Count == 0 ? $"Nothing big since {Words.When(before.TakenAt)}." : $"Since {Words.When(before.TakenAt)}.");
    }

    // ---- The picked thing ----

    private void Pick(Spot? spot)
    {
        _picked = spot;
        _many = [];
        _manyPicked = 0;
        if (_isOut)
        {
            Cosmos.Pick(spot?.Path);
            ShowRescan();
        }
        else Map.Pick(spot?.Path);
        Describe(spot);
        var inList = List.SelectedItems.Count == 1 ? (List.SelectedItem as FolderRow)?.Spot : null;
        if (spot?.Path is not { } path)
        {
            // Totals like "Smaller things" are only in the list, so leave them picked there.
            if (spot is null || spot != inList) Select(null);
            return;
        }
        if (inList?.Path == path) return;
        if (IsTree && (spot.Folder?.Above ?? spot.Owner?.Outer) is { Above: not null } above)
        {
            Reveal(above);
            if (_rows.FirstOrDefault(r => r.Spot.Folder == above) is { IsOpen: false } closed) Toggle(closed);
        }
        Select(_rows.FirstOrDefault(r => r.Spot.Path == path));
    }

    /// <summary>Several things picked in the list. They're only for moving, so the map stays put.</summary>
    private void PickMany(IReadOnlyList<Spot> spots)
    {
        _picked = null;
        _manyPicked = spots.Count;
        _many = Spot.Outermost(spots.Where(s => !s.IsProtected));
        if (_isOut) Cosmos.Pick(null);
        else Map.Pick(null);
        ShowRescan();
        Describe(null);
    }

    private void DescribeMany()
    {
        var kept = _manyPicked - _many.Count;
        PickedName.Text = _many.Count == 0 ? $"{_manyPicked} picked" : $"{_many.Count} picked  {Words.Size(_many.Sum(s => s.Bytes))}";
        PickedPath.Text = _many.Count == 0 ? _isOut ? "Click one to go back to just that." : WhyNot("these")
            : kept == 0 ? "Move them together, or click one to go back to just that."
            : $"Leaves out {kept} more: needed by Windows or your programs, or inside something else you picked.";
        ShowButtons();
    }

    private void Describe(Spot? spot)
    {
        if (IsMany && spot is null)
        {
            DescribeMany();
            return;
        }
        if (_isOut && spot is null)
        {
            DescribeDrives();
            return;
        }
        PickedName.Text = spot is not null ? $"{spot.Name}{(_isOut && HasPcs && OtherPc.Is(spot.Path) ? $" on {OtherPc.NameOf(spot.Path!)}" : "")}  {Words.Size(spot.Bytes)}"
            : _here is null ? "" : $"{(_here.Parent is null ? Words.Letter(_here.Name) : _here.Name)}  {Words.Size(_here.TotalBytes)}";
        PickedPath.Text = spot is null ? _here is null || Root is null || !_drives.TryGetValue(Root, out var drive) ? "" : $"{Freshness(drive.Check)} {(ListChoice.IsChecked == true ? "Open folders with the arrows. Hold Ctrl to pick several." : $"Bigger {(Map == Chart ? "star" : "world")}, more space. Scroll to zoom, drag to move, double-click to go in.")}"
            : _isOut ? spot.IsAway ? $"Its PC isn't answering. {spot.Where}" : spot.Where : spot.Path is { } at ? Words.Place(at) : (spot.Where.Length > 0 ? spot.Where : "Too small to list one by one");
        ShowButtons();
    }

    private void ShowButtons()
    {
        AskButton.IsEnabled = CanAsk;
        GoInButton.IsEnabled = _isOut ? _picked is not null : _picked?.Folder is { HasInside: true };
        ExplorerButton.IsEnabled = _picked?.Path is { } shown && !OtherPc.Is(shown);
        BinButton.IsEnabled = EraseButton.IsEnabled = Movable.Count > 0;
        BinButton.ToolTip = EraseButton.ToolTip = BinButton.IsEnabled || !IsMany && _picked?.Path is null ? null
            : _isOut ? "Only things inside a drive can be moved"
            : _leaving.Count > 0 && (_picked?.Path is not { } path || _leaving.Contains(path)) ? "It's already on its way out" : WhyNot("this");
    }

    private string WhyNot(string what) => OtherPc.Is(Root) ? "Space Daddy only looks at other PCs. It can't remove anything there" : $"Windows or your programs need {what}";

    private static void ShowInExplorer(Spot spot)
    {
        if (!OtherPc.Is(spot.Path)) Process.Start("explorer.exe", spot.File is not null ? $"/select,\"{spot.Path}\"" : $"\"{spot.Path}\"");
    }

    internal async Task MoveToBinAsync()
    {
        var chosen = Movable;
        if (chosen.Count == 0 || !await Ask(AskToMove(chosen))) return;

        var result = new BinResult([], []);
        var gone = await RemoveAsync(chosen, $"Moving {NameOf(chosen)} to the Recycle Bin", 0, async (paths, _, cancel) => result = await RecycleBin.SendAsync(paths, cancel));
        if (gone.Count > 0) Moved?.Invoke(NameOf(gone), gone.Sum(s => s.Bytes), result.Moved);
        var tooBig = chosen.Where(s => result.WontFit.Contains(s.Path)).ToList();
        if (tooBig.Count > 0) WontFit?.Invoke($"The Recycle Bin can't take {NameOf(tooBig)} ({Words.Size(tooBig.Sum(s => s.Bytes))}), so it's still there.", () => EraseAsync(tooBig));
        else if (gone.Count == 0) Said?.Invoke($"{NameOf(chosen)} is still there. A program may be using it.");
    }

    internal async Task EraseAsync(IReadOnlyList<Spot> chosen)
    {
        if (chosen.Count == 0 || !await Ask(AskToErase(chosen))) return;

        var result = new Erased(0, false);
        var gone = await RemoveAsync(chosen, $"Deleting {NameOf(chosen)}", Math.Max(1, chosen.Sum(s => s.Bytes)), async (paths, progress, cancel) => result = await Task.Run(() => Eraser.Erase(paths, progress, cancel)));
        var left = chosen.Except(gone).ToList();
        if (left.Count == 0)
        {
            Said?.Invoke($"Deleted {NameOf(gone)} ({Words.Size(gone.Sum(s => s.Bytes))}) for good.");
            return;
        }
        Said?.Invoke(result.WasStopped ? $"Stopped. Some of {NameOf(left)} may have gone already." : $"Some of {NameOf(left)} is still there. A program may be using it.");
        foreach (var folder in left.Select(s => s.Folder ?? s.Owner).OfType<FolderNode>().Distinct()) await RescanAsync(folder);
    }

    /// <summary>Runs the work without holding anything up, then takes what went off the map.</summary>
    /// <returns>The ones that have gone.</returns>
    private async Task<IReadOnlyList<Spot>> RemoveAsync(IReadOnlyList<Spot> chosen, string what, long expected, Func<IReadOnlyList<string>, IProgress<long>, CancellationToken, Task> work)
    {
        var paths = chosen.Select(s => s.Path).OfType<string>().Where(_leaving.Add).ToList();
        ShowButtons();
        try
        {
            if (paths.Count > 0) await RunJob(what, expected, (progress, cancel) => work(paths, progress, cancel));
            var gone = await Task.Run(() => chosen.Where(s => s.Path is { } path && !RecycleBin.Exists(path)).ToList());
            TakeOut(gone.Select(s => s.Path).OfType<string>());
            return gone;
        }
        finally
        {
            _leaving.ExceptWith(paths);
            ShowButtons();
        }
    }

    // Live updates leave these alone until it's over, or the same change would be counted twice.
    private bool IsLosing(string folder) => _leaving.Any(p => Protected.IsAtOrInside(folder, p) || folder.Equals(Path.GetDirectoryName(p), StringComparison.OrdinalIgnoreCase));

    private static string NameOf(IReadOnlyList<Spot> spots) => spots is [var one] ? one.Name : $"{spots.Count} things";

    internal static Question AskToMove(IReadOnlyList<Spot> chosen)
    {
        const string later = "You can put it back until you empty the bin.";
        if (chosen is [var one]) return new($"Move {one.Name} to the Recycle Bin?", $"{Words.Size(one.Bytes)} in {Path.GetDirectoryName(one.Path)}\n\n{later}", "Move it");
        return new($"Move {chosen.Count} things ({Words.Size(chosen.Sum(s => s.Bytes))}) to the Recycle Bin?", $"{Names(chosen)}\n\n{later.Replace("it back", "them back")}", "Move them");
    }

    internal static Question AskToErase(IReadOnlyList<Spot> chosen)
    {
        const string never = "This can't be undone. It doesn't go to the Recycle Bin.";
        if (chosen is [var one]) return new($"Delete {one.Name} for good?", $"{Words.Size(one.Bytes)} in {Path.GetDirectoryName(one.Path)}\n\n{never}", "Delete it for good", true);
        return new($"Delete {chosen.Count} things ({Words.Size(chosen.Sum(s => s.Bytes))}) for good?", $"{Names(chosen)}\n\n{never.Replace("It doesn't", "They don't")}", "Delete them for good", true);
    }

    private static string Names(IReadOnlyList<Spot> chosen)
    {
        var names = string.Join("\n", chosen.OrderByDescending(s => s.Bytes).Take(NamesToAsk).Select(s => $"{s.Name}  ({Words.Size(s.Bytes)})"));
        var more = chosen.Count > NamesToAsk ? $"\nand {chosen.Count - NamesToAsk} more" : "";
        return names + more;
    }

    /// <summary>These have left the disk, so take them off the map without a new scan.</summary>
    public void TakeOut(IEnumerable<string> paths)
    {
        var changed = new List<string>();
        foreach (var path in paths)
        {
            if (OwnerOf(path) is not { } owner) continue;
            var name = Path.GetFileName(path);
            var folder = owner.Children.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var file = owner.BigFiles.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (folder is not null) owner.Remove(folder);
            else if (file is not null) owner.Remove(file);
            else continue;
            _takenOut[path] = (folder, file);
            changed.Add(path);
        }
        KeepChanges(changed);
    }

    // Things can go to the bin while a drive is being read, after the scan has already counted them.
    private void TakeOutGone(string root) =>
        TakeOut(_takenOut.Keys.Where(p => root.Equals(Path.GetPathRoot(p), StringComparison.OrdinalIgnoreCase) && !RecycleBin.Exists(p)).ToList());

    /// <summary>Undoes TakeOut for the ones that are back on the disk.</summary>
    public void PutBack(IEnumerable<string> paths)
    {
        var changed = new List<string>();
        foreach (var path in paths)
        {
            if (!_takenOut.Remove(path, out var was) || OwnerOf(path) is not { } owner) continue;
            if (was.Folder is not null) owner.Return(was.Folder);
            else if (was.File is not null) owner.Return(was.File);
            changed.Add(path);
        }
        KeepChanges(changed);
    }

    private FolderNode? OwnerOf(string path)
    {
        if (Path.GetDirectoryName(path) is not { } home || !_drives.TryGetValue(Path.GetPathRoot(path) ?? path, out var drive)) return null;
        var node = drive.Tree.Nearest(home);
        return node.Path.Equals(home, StringComparison.OrdinalIgnoreCase) ? node : null;
    }

    // The saved check has to match, or removed things would be back next time.
    private void KeepChanges(IEnumerable<string> changed)
    {
        var roots = changed.Select(p => Path.GetPathRoot(p) ?? p).Distinct(StringComparer.OrdinalIgnoreCase).Where(_drives.ContainsKey).ToList();
        if (roots.Count == 0) return;
        foreach (var root in roots)
        {
            var drive = _drives[root];
            var check = Snapshot.From(drive.Tree, drive.Check.TotalBytes, drive.Check.FreeBytes, drive.Check.TakenAt) with { FileCount = drive.Check.FileCount, Kinds = drive.Check.Kinds };
            _drives[root] = drive with { Check = check };
            Settings.TrySave(check);
        }
        Chart.Forget();
        Galaxy.Forget();
        // Changes to one drive shouldn't disturb you on another.
        if (_here is not null && Root is not null && roots.Contains(Root, StringComparer.OrdinalIgnoreCase) && _drives.ContainsKey(Root)) ShowAgain(Root, _here.Path);
        Changed?.Invoke();
    }

    private async Task RescanAsync(FolderNode? folder)
    {
        if (folder is null || Path.GetPathRoot(folder.Path) is not { } root || IsBeingRead(root)) return;
        if (OtherPc.Is(root))
        {
            await ReadDriveAsync(root);
            return;
        }
        // If it has gone, the folder it was in is what changed.
        while (folder.Parent is { } parent && !Directory.Exists(folder.Path)) folder = parent;
        if (folder.Parent is null)
        {
            await ReadDriveAsync(root);
            return;
        }

        FolderNode? fresh = null;
        await RunScan(root, $"Reading {folder.Name}", 0, async (progress, cancel) =>
        {
            fresh = await Scanner.ScanAsync(folder.Path, progress, cancel);
            return null;
        });
        if (fresh is null) return;
        folder.Update(fresh);
        KeepChanges([folder.Path]);
        TakeOutGone(root);
    }

    // ---- Events ----

    private void OnDriveChip(object sender, RoutedEventArgs e)
    {
        // Drawing the chip for the current drive ticks it too.
        if (((FrameworkElement)sender).DataContext is not DriveChip { IsHere: false } chip) return;
        if (chip.Root.StartsWith(InPc, StringComparison.Ordinal)) ShowPc(chip.Root[InPc.Length..]);
        else GoToAsync(chip.Root).Go();
    }

    private void OnCrumb(object sender, RoutedEventArgs e)
    {
        var crumb = (Crumb)((FrameworkElement)sender).DataContext;
        if (crumb.Folder is { } folder) Visit(folder);
        else ShowPc(crumb.Pc!);
    }

    private void OnView(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        if (sender != ListChoice) _picture = (RadioButton)sender;
        var isList = ListChoice.IsChecked == true;
        ShowLayers();
        ListColumn.Width = isList ? new(1, GridUnitType.Star) : new(PanelWidth);
        GalaxyColumn.Width = isList ? new(0) : new(1, GridUnitType.Star);
        // Only the one on show is kept up to date, so the other has to catch up.
        if (_here is not null && !_isOut)
        {
            Map.GoTo(_here);
            Map.Pick(_picked?.Path);
        }
        Describe(_picked);
    }

    private void OnPanelSize(object sender, SizeChangedEventArgs e)
    {
        var edge = Galaxy.Margin;
        Galaxy.Covered = new(SidePanel.ActualWidth - edge.Left, TopBar.ActualHeight - edge.Top, 0, BottomBar.ActualHeight + 12 - edge.Bottom);
        // The chart fills its corners, so it also keeps clear of the path.
        Chart.Covered = Cosmos.Covered = Galaxy.Covered with { Top = Galaxy.Covered.Top + CrumbBar.ActualHeight };
    }

    private void OnToggle(object sender, RoutedEventArgs e) => Toggle((FolderRow)((FrameworkElement)sender).DataContext);

    private void OnListKind(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        if (Search.Text.Length > 0) Search.Clear();
        FillList();
        if (_picked is not null) Pick(_picked);
        else if (_here is not null) Reveal(_here);
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _typing.Stop();
        _typing.Start();
    }

    private void OnListPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (List.SelectedItems.Count > 1)
        {
            PickMany([.. List.SelectedItems.OfType<FolderRow>().Select(r => r.Spot)]);
            return;
        }
        if (List.SelectedItem is not FolderRow { Spot: var spot })
        {
            Pick(null);
            return;
        }
        // Bring the galaxy to wherever this lives, so the two never disagree.
        if ((spot.Folder?.Above ?? spot.Owner?.Outer) is { } home && home != _here) Visit(home, spot);
        else Pick(spot);
    }

    private void OnListOpened(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || List.SelectedItem is not FolderRow row || e.OriginalSource is DependencyObject from && IsInButton(from)) return;
        if (row.CanOpen && (ListChoice.IsChecked == true || row.Spot.Kind is not null)) Toggle(row);
        else Open(row.Spot);
    }

    private static bool IsInButton(DependencyObject? from)
    {
        while (from is Visual and not ListBoxItem and not Button) from = VisualTreeHelper.GetParent(from);
        return from is Button;
    }

    // Left and right close and open folders, the way they do in Explorer.
    private bool StepTree(Key key)
    {
        if (!List.IsKeyboardFocusWithin || List.SelectedItem is not FolderRow row || !(IsTree || IsKinds)) return false;
        var at = _rows.IndexOf(row);
        if (key == Key.Right && row is { CanOpen: true, IsOpen: false } || key == Key.Left && row.IsOpen) Toggle(row);
        else if (key == Key.Right && row.IsOpen && at + 1 < _rows.Count) Focus(_rows[at + 1]);
        else if (key == Key.Left && _rows.Take(at).LastOrDefault(r => r.Depth < row.Depth) is { } above) Focus(above);
        return true;
    }

    private void Focus(FolderRow row)
    {
        List.SelectedItem = row;
        List.ScrollIntoView(row);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    private void OnGoIn(object sender, RoutedEventArgs e)
    {
        if (_picked is not null) Open(_picked);
    }

    private void OnExplorer(object sender, RoutedEventArgs e)
    {
        if (_picked?.Path is not null) ShowInExplorer(_picked);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var paths = (IsMany ? _many : _picked is null ? [] : [_picked]).Select(s => s.Path).OfType<string>().Select(p => OtherPc.Is(p) ? OtherPc.PathThere(p) : p).ToList();
        if (paths.Count > 0) Clipboard.SetText(string.Join(Environment.NewLine, paths));
    }

    // A folder that only wraps another is skipped on screen, so the rule skips it too.
    private string? RuleFolder => _picked?.Folder is { } folder && new KeepRule("", folder.Contents.Path, KeepRule.Everything, 1).Problem() is null ? folder.Contents.Path : null;

    private void OnActions(object sender, RoutedEventArgs e)
    {
        foreach (var item in ((ContextMenu)sender).Items.OfType<MenuItem>())
        {
            if (item.Tag is "Ask") FillAsk(item);
            item.IsEnabled = item.Tag switch { "Ask" => CanAsk, "Rule" => RuleFolder is not null, "GoIn" => GoInButton.IsEnabled, "Explorer" => ExplorerButton.IsEnabled, "Bin" => BinButton.IsEnabled, "Rescan" => !IsMany && !IsBeingRead(_isOut ? _picked?.Path : Root), _ => true };
        }
    }

    private void OnRule(object sender, RoutedEventArgs e)
    {
        if (RuleFolder is { } folder) RuleWanted?.Invoke(folder);
    }

    private void OnBin(object sender, RoutedEventArgs e) => MoveToBinAsync().Go();

    private void OnErase(object sender, RoutedEventArgs e) => EraseAsync(Movable).Go();

    private void OnAddDrive(object sender, RoutedEventArgs e) => AddDriveMenu().IsOpen = true;

    private ContextMenu AddDriveMenu()
    {
        var menu = new ContextMenu { PlacementTarget = AddDriveButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var drive in _spareDrives)
        {
            var item = new MenuItem { Header = drive.Title, InputGestureText = Words.Size(drive.Bytes) };
            item.Click += (_, _) => DriveWanted?.Invoke(drive.Root);
            menu.Items.Add(item);
        }
        if (_spareDrives.Count > 0) menu.Items.Add(new Separator());
        var other = new MenuItem { Header = "On another PC" };
        other.Click += (_, _) => OtherPcWanted?.Invoke();
        menu.Items.Add(other);
        var settings = new MenuItem { Header = "All drives" };
        settings.Click += (_, _) => SettingsWanted?.Invoke();
        menu.Items.Add(settings);
        return menu;
    }

    private void OnBack(object sender, RoutedEventArgs e) => Step(_back, _forward);

    private void OnForward(object sender, RoutedEventArgs e) => Step(_forward, _back);

    private void OnUp(object sender, RoutedEventArgs e) => GoUp();

    private void OnRescan(object sender, RoutedEventArgs e) => RescanAsync(ToRescan).Go();

    // A file can't be scanned by itself, so its folder is.
    private void OnRescanPicked(object sender, RoutedEventArgs e) => RescanAsync(_picked?.Folder ?? _picked?.Owner ?? ToRescan).Go();

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (e.ChangedButton == MouseButton.XButton1) Step(_back, _forward);
        if (e.ChangedButton == MouseButton.XButton2) Step(_forward, _back);
    }

    /// <summary>Called by the window, so shortcuts work wherever the focus is.</summary>
    public bool HandleKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Alt && key == Key.Left) Step(_back, _forward);
        else if (modifiers == ModifierKeys.Alt && key == Key.Right) Step(_forward, _back);
        else if (modifiers == ModifierKeys.Control && key == Key.F && !_isOut) Search.Focus();
        else if (key == Key.F5 && _isSystem) return false;
        else if (key == Key.F5) RescanAsync(ToRescan).Go();
        else if (key == Key.Escape && Search.Text.Length > 0) Search.Clear();
        else if (modifiers == ModifierKeys.Shift && key == Key.Delete && !Search.IsKeyboardFocused && Movable.Count > 0) EraseAsync(Movable).Go();
        else if (Search.IsKeyboardFocused || modifiers != ModifierKeys.None) return false;
        else if (key is Key.Left or Key.Right) return StepTree(key);
        else if (key == Key.Back) GoUp();
        else if (key == Key.Enter && _picked is not null && List.IsKeyboardFocusWithin)
        {
            if (_picked.Kind is not null && List.SelectedItem is FolderRow kind) Toggle(kind);
            else Open(_picked);
        }
        else if (key == Key.Delete && Movable.Count > 0) MoveToBinAsync().Go();
        else return false;
        return true;
    }
}
