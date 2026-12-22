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

public sealed record DriveChip(string Root, string Letter, string FreeText, double UsedPercent, Brush Colour, bool IsHere)
{
    public string Spoken => $"{Letter}: {FreeText}";
}

public partial class MapView : UserControl
{
    private const int LongestList = 200;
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
    private bool _syncing;

    public MapView()
    {
        InitializeComponent();
        foreach (var map in new ISkyMap[] { Chart, Galaxy })
        {
            map.Picked += Pick;
            map.Opened += Open;
            map.Arrived += folder => Visit(folder);
            map.Hovered += s => Describe(s ?? _picked);
            map.Rushing += amount => Rushing?.Invoke(amount);
        }
        _typing.Tick += (_, _) =>
        {
            _typing.Stop();
            FillList();
        };
        Describe(null);
    }

    /// <summary>Runs a scan with the window's progress bar, given how many files to expect, or 0 if nobody knows. Null when stopped, or when another scan is running.</summary>
    public Func<string, long, Func<IProgress<ScanProgress>, CancellationToken, Task<Snapshot?>>, Task<Snapshot?>> RunScan { get; set; } = (_, _, _) => Task.FromResult<Snapshot?>(null);

    public event Action? Changed;

    /// <summary>Something went to the Recycle Bin: its name, its size, and what can be put back.</summary>
    public event Action<string, long, IReadOnlyList<Binned>>? Moved;

    /// <summary>A rule is wanted for the folders inside this one.</summary>
    public event Action<string>? RuleWanted;

    public event Action<double>? Rushing;

    private ISkyMap Map => GalaxyChoice.IsChecked == true ? Galaxy : Chart;

    private bool IsTree => FolderList.IsChecked == true && Search.Text.Trim().Length == 0;

    private string? Root => _here is null ? null : Path.GetPathRoot(_here.Path);

    /// <summary>Starts reading the first drive's saved check before there is a window to show it in.</summary>
    public static void ReadEarly() => _early = Task.Run(() => File.Exists(Settings.File) && Settings.Load().ReadyDrives().FirstOrDefault() is { } first ? Read(first.Name) : null);

    private static Drive? Read(string root) => Settings.Snapshots.Load(root, 1).FirstOrDefault() is { } saved ? new(saved, saved.ToTree()) : null;

    public async Task StartAsync(IEnumerable<string> roots)
    {
        _roots = [.. roots];
        ShowChips();
        if (_roots.Length > 0) await GoToAsync(_roots[0]);
    }

    /// <summary>A newer check of a whole drive, from anywhere in the app.</summary>
    public void Use(Snapshot check)
    {
        _drives[check.Drive] = new(check, check.ToTree());
        if (Root is not null && Root.Equals(check.Drive, StringComparison.OrdinalIgnoreCase) && _here is not null) Show(_drives[check.Drive].Tree.Nearest(_here.Path).Outer);
        else ShowChips();
    }

    public async Task GoToAsync(string path)
    {
        var root = Path.GetPathRoot(path) ?? path;
        if (!_drives.ContainsKey(root))
        {
            var early = _early;
            _early = null;
            if (early is { IsFaulted: false } && await early is { } ready && ready.Check.Drive.Equals(root, StringComparison.OrdinalIgnoreCase)) _drives[root] = ready;
            else if (await Task.Run(() => Read(root)) is { } saved) _drives[root] = saved;
            else if (await ScanDriveAsync(root) is null)
            {
                ShowChips();
                return;
            }
        }
        var node = _drives[root].Tree.Nearest(path).Outer;
        if (node.HasInside || node.Above is null) Visit(node);
        else Visit(node.Above, Spot.For(node, node.Above.TotalBytes));
    }

    private async Task<Snapshot?> ScanDriveAsync(string root)
    {
        if (_here is null) EmptyText.Text = $"Reading {Words.Letter(root)} for the first time.\nAfter this it opens straight away.";
        var check = await RunScan($"Reading {Words.Letter(root)}", _drives.TryGetValue(root, out var known) ? known.Check.FileCount : 0, async (progress, cancel) => await NightWatch.CheckAsync(new DriveInfo(root), progress, cancel));
        if (check is not null) _drives[root] = new(check, check.ToTree());
        else if (_here is null) EmptyText.Text = "Pick a drive above to start.";
        return check;
    }

    // ---- Moving around ----

    private void Visit(FolderNode node, Spot? pick = null)
    {
        if (_here is not null && _here.Path != node.Path)
        {
            _back.Push(_here.Path);
            _forward.Clear();
        }
        Show(node, pick);
    }

    private void Show(FolderNode node, Spot? pick = null)
    {
        _here = node;
        EmptyText.Text = node.TotalBytes == 0 ? "This folder is empty." : "";
        Map.GoTo(node);
        if (Root is not null && _drives.TryGetValue(Root, out var drive) && drive.Check != _listed) FillList();
        Pick(pick);
        if (pick is null) Reveal(node);

        var trail = new List<FolderNode>();
        for (var n = node; n is not null; n = n.Above) trail.Insert(0, n);
        Crumbs.ItemsSource = trail;
        BackButton.IsEnabled = _back.Count > 0;
        ForwardButton.IsEnabled = _forward.Count > 0;
        UpButton.IsEnabled = node.Above is not null;
        RescanButton.Content = node.Above is null ? "Rescan drive" : "Rescan this folder";
        ShowChips();
    }

    private void ShowChips() => DriveChips.ItemsSource = _roots.Select(r => new DriveInfo(r)).Where(d => d.IsReady).Select(d =>
    {
        var used = 100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize;
        return new DriveChip(d.Name, d.Name[..1], $"{Words.Size(d.TotalFreeSpace)} free", used, used > 95 ? Palette.Act : used > 88 ? Palette.Watch : Palette.Fine, d.Name.Equals(Root, StringComparison.OrdinalIgnoreCase));
    }).ToList();

    private void Open(Spot spot)
    {
        if (spot.Folder is { HasInside: true } folder) Visit(folder.Outer);
        else if (spot.File is not null) ShowInExplorer(spot);
    }

    private void GoUp()
    {
        if (_here?.Above is { } above) Visit(above);
    }

    private void Step(Stack<string> from, Stack<string> to)
    {
        if (_here is null || !from.TryPop(out var path) || !_drives.TryGetValue(Path.GetPathRoot(path) ?? path, out var drive)) return;
        to.Push(_here.Path);
        Show(drive.Tree.Nearest(path).Outer);
    }

    // ---- The list ----

    private void FillList()
    {
        if (_here is null || Root is null || !_drives.TryGetValue(Root, out var drive)) return;
        var words = Search.Text.Trim();
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        _listed = drive.Check;
        string? note = null;
        List<Spot> spots;
        if (words.Length > 0)
        {
            var folders = drive.Tree.Everything().Where(f => f.Parent is not null && Matches(f.Name)).Select(f => Spot.For(f, drive.Tree.TotalBytes));
            var files = drive.Tree.Everything().SelectMany(f => f.BigFiles.Where(b => Matches(b.Name)).Select(b => Spot.For(f, b, drive.Tree.TotalBytes)));
            spots = [.. folders.Concat(files).OrderByDescending(s => s.Bytes).Take(LongestList)];
            note = spots.Count == 0 ? $"Nothing over 20 MB on {Words.Letter(Root)} matches." : $"On all of {Words.Letter(Root)}, biggest first.";
        }
        else if (FileList.IsChecked == true)
        {
            spots = [.. drive.Tree.Everything().SelectMany(f => f.BigFiles.Select(b => Spot.For(f, b, drive.Tree.TotalBytes))).OrderByDescending(s => s.Bytes).Take(LongestList)];
            note = drive.Check.Files is null ? "Rescan the drive once to see its big files." : spots.Count == 0 ? $"No files over 20 MB on {Words.Letter(Root)}." : $"On all of {Words.Letter(Root)}, biggest first.";
        }
        else if (GrewList.IsChecked == true)
        {
            (spots, note) = Grew(drive);
        }
        else
        {
            spots = [];
        }

        _rows = IsTree ? new(TreeRows(drive.Tree, 0).Concat(Hidden(drive.Check))) : new(spots.Select(s => new FolderRow(s)));
        _syncing = true;
        List.ItemsSource = _rows;
        _syncing = false;
        ListNote.Text = note;
        ListNote.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;

        bool Matches(string name) => name.Contains(words, StringComparison.CurrentCultureIgnoreCase);
    }

    private IEnumerable<FolderRow> TreeRows(FolderNode folder, int depth) => Spot.Inside(folder.Contents).SelectMany(spot =>
    {
        var inside = spot.Folder is { HasInside: true } f ? f : null;
        var isOpen = inside is not null && _openFolders.Contains(inside.Path);
        var row = new FolderRow(spot, depth, inside is not null, isOpen);
        return isOpen && inside is not null ? TreeRows(inside, depth + 1).Prepend(row) : [row];
    });

    private static IEnumerable<FolderRow> Hidden(Snapshot check)
    {
        var hidden = check.TotalBytes - check.FreeBytes - check.Folders.GetValueOrDefault(check.Drive);
        return hidden >= HiddenWorthShowing ? [new FolderRow(new("Hidden by Windows", hidden, 100.0 * hidden / check.TotalBytes, 0) { Where = "Needs admin rights to read" })] : [];
    }

    private void Toggle(FolderRow row)
    {
        var at = _rows.IndexOf(row);
        if (at < 0 || !row.CanOpen || row.Spot.Folder is not { } folder) return;
        row.IsOpen = !row.IsOpen;
        if (row.IsOpen)
        {
            _openFolders.Add(folder.Path);
            foreach (var inside in TreeRows(folder, row.Depth + 1)) _rows.Insert(++at, inside);
            return;
        }
        _openFolders.Remove(folder.Path);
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
        List.SelectedItem = row;
        if (row is not null) List.ScrollIntoView(row);
        _syncing = false;
    }

    private static (List<Spot> Spots, string Note) Grew(Drive drive)
    {
        var history = Settings.Snapshots.Load(drive.Check.Drive);
        if (history.Count < 2) return ([], "This needs two checks to compare. Come back tomorrow.");

        var latest = history[^1];
        var before = history.LastOrDefault(s => latest.TakenAt - s.TakenAt >= OneNight) ?? history[0];
        var grew = Growth.Grew(before, latest).Select(c =>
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
        Map.Pick(spot?.Path);
        Describe(spot);
        if (spot?.Path is not { } path)
        {
            Select(null);
            return;
        }
        if ((List.SelectedItem as FolderRow)?.Spot.Path == path) return;
        if (IsTree && (spot.Folder?.Above ?? spot.Owner?.Outer) is { Above: not null } above)
        {
            Reveal(above);
            if (_rows.FirstOrDefault(r => r.Spot.Folder == above) is { IsOpen: false } closed) Toggle(closed);
        }
        Select(_rows.FirstOrDefault(r => r.Spot.Path == path));
    }

    private void Describe(Spot? spot)
    {
        PickedName.Text = spot is not null ? $"{spot.Name}  {Words.Size(spot.Bytes)}"
            : _here is null ? "" : $"{(_here.Parent is null ? Words.Letter(_here.Name) : _here.Name)}  {Words.Size(_here.TotalBytes)}";
        PickedPath.Text = spot is null ? _here is null || Root is null || !_drives.TryGetValue(Root, out var drive) ? "" : $"Checked {Words.When(drive.Check.TakenAt)}. {(ListChoice.IsChecked == true ? "Open folders with the arrows." : $"Bigger {(Map == Chart ? "star" : "world")}, more space. Scroll to zoom, drag to move, double-click to go in.")}"
            : spot.Path ?? "Too small to list one by one";

        var hasPath = _picked?.Path is not null;
        GoInButton.IsEnabled = _picked?.Folder is { HasInside: true };
        ExplorerButton.IsEnabled = hasPath;
        BinButton.IsEnabled = hasPath && _picked is { IsProtected: false };
        BinButton.ToolTip = hasPath && !BinButton.IsEnabled ? "Windows or your programs need this" : null;
    }

    private static void ShowInExplorer(Spot spot) => Process.Start("explorer.exe", spot.File is not null ? $"/select,\"{spot.Path}\"" : $"\"{spot.Path}\"");

    private void MoveToBin(Spot spot)
    {
        if (spot.Path is not { } path || spot.IsProtected || Window.GetWindow(this) is not { } window) return;
        if (MessageBox.Show(window, $"Move {spot.Name} ({Words.Size(spot.Bytes)}) to the Recycle Bin?\n\n{path}\n\nYou can put it back until you empty the bin.", "Space Daddy", MessageBoxButton.OKCancel, MessageBoxImage.None, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;

        var binned = RecycleBin.Send(new WindowInteropHelper(window).Handle, [path]);
        if (RecycleBin.Exists(path))
        {
            PickedPath.Text = "Some of it is still there. A program may be using it. Rescan to see what's left.";
            return;
        }
        TakeOut([path]);
        Moved?.Invoke(spot.Name, spot.Bytes, binned);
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
            var check = Snapshot.From(drive.Tree, drive.Check.TotalBytes, drive.Check.FreeBytes, drive.Check.TakenAt) with { FileCount = drive.Check.FileCount };
            _drives[root] = drive with { Check = check };
            Settings.Snapshots.Save(check);
        }
        Chart.Forget();
        Galaxy.Forget();
        if (_here is not null && Root is not null && _drives.TryGetValue(Root, out var shown)) Show(shown.Tree.Nearest(_here.Path).Outer);
        Changed?.Invoke();
    }

    private async Task RescanAsync()
    {
        if (_here is null || Root is not { } root) return;
        if (_here.Parent is null || !Directory.Exists(_here.Path))
        {
            if (await ScanDriveAsync(root) is not null) Show(_drives[root].Tree.Nearest(_here.Path).Outer);
            Changed?.Invoke();
            return;
        }

        var folder = _here;
        FolderNode? fresh = null;
        await RunScan($"Reading {folder.Name}", 0, async (progress, cancel) =>
        {
            fresh = await Scanner.ScanAsync(folder.Path, progress, cancel);
            return null;
        });
        if (fresh is null) return;
        folder.Update(fresh);
        KeepChanges([folder.Path]);
    }

    // ---- Events ----

    private void OnDriveChip(object sender, RoutedEventArgs e)
    {
        // Drawing the chip for the current drive ticks it too.
        if (((FrameworkElement)sender).DataContext is DriveChip { IsHere: false } chip) _ = GoToAsync(chip.Root);
    }

    private void OnCrumb(object sender, RoutedEventArgs e) => Visit((FolderNode)((FrameworkElement)sender).DataContext);

    private void OnView(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        var isList = ListChoice.IsChecked == true;
        CrumbBar.Visibility = isList ? Visibility.Collapsed : Visibility.Visible;
        Chart.Visibility = ChartChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Galaxy.Visibility = GalaxyChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ListColumn.Width = isList ? new(1, GridUnitType.Star) : new(PanelWidth);
        GalaxyColumn.Width = isList ? new(0) : new(1, GridUnitType.Star);
        // Only the one on show is kept up to date, so the other has to catch up.
        if (_here is not null) Map.GoTo(_here);
        Map.Pick(_picked?.Path);
        Describe(_picked);
    }

    private void OnPanelSize(object sender, SizeChangedEventArgs e)
    {
        var edge = Galaxy.Margin;
        Galaxy.Covered = new(SidePanel.ActualWidth - edge.Left, TopBar.ActualHeight - edge.Top, 0, BottomBar.ActualHeight + 12 - edge.Bottom);
        // The chart fills its corners, so it also keeps clear of the path.
        Chart.Covered = Galaxy.Covered with { Top = Galaxy.Covered.Top + CrumbBar.ActualHeight };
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
        if (_syncing || List.SelectedItem is not FolderRow { Spot: var spot }) return;
        // Bring the galaxy to wherever this lives, so the two never disagree.
        if ((spot.Folder?.Above ?? spot.Owner?.Outer) is { } home && home != _here) Visit(home, spot);
        else Pick(spot);
    }

    private void OnListOpened(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || List.SelectedItem is not FolderRow row || e.OriginalSource is DependencyObject from && IsInButton(from)) return;
        if (ListChoice.IsChecked == true && row.CanOpen) Toggle(row);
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
        if (!List.IsKeyboardFocusWithin || List.SelectedItem is not FolderRow row || !IsTree) return false;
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
        if (_picked?.Path is { } path) Clipboard.SetText(path);
    }

    // A folder that only wraps another is skipped on screen, so the rule skips it too.
    private string? RuleFolder => _picked?.Folder is { } folder && new KeepRule("", folder.Contents.Path, KeepRule.Everything, 1).Problem() is null ? folder.Contents.Path : null;

    private void OnActions(object sender, RoutedEventArgs e)
    {
        foreach (var item in ((ContextMenu)sender).Items.OfType<MenuItem>().Where(i => i.Tag is "Rule")) item.IsEnabled = RuleFolder is not null;
    }

    private void OnRule(object sender, RoutedEventArgs e)
    {
        if (RuleFolder is { } folder) RuleWanted?.Invoke(folder);
    }

    private void OnBin(object sender, RoutedEventArgs e)
    {
        if (_picked is not null) MoveToBin(_picked);
    }

    private void OnBack(object sender, RoutedEventArgs e) => Step(_back, _forward);

    private void OnForward(object sender, RoutedEventArgs e) => Step(_forward, _back);

    private void OnUp(object sender, RoutedEventArgs e) => GoUp();

    private void OnRescan(object sender, RoutedEventArgs e) => _ = RescanAsync();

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
        else if (modifiers == ModifierKeys.Control && key == Key.F) Search.Focus();
        else if (key == Key.F5) _ = RescanAsync();
        else if (key == Key.Escape && Search.Text.Length > 0) Search.Clear();
        else if (Search.IsKeyboardFocused || modifiers != ModifierKeys.None) return false;
        else if (key is Key.Left or Key.Right) return StepTree(key);
        else if (key == Key.Back) GoUp();
        else if (key == Key.Enter && _picked is not null && List.IsKeyboardFocusWithin) Open(_picked);
        else if (key == Key.Delete && _picked is not null) MoveToBin(_picked);
        else return false;
        return true;
    }
}
