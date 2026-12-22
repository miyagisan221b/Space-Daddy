using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DiscoDaddy.Core;

namespace DiscoDaddy.App;

public sealed record DriveChip(string Root, string Text, bool IsHere);

public partial class MapView : UserControl
{
    private const int LongestList = 200;
    private const long HiddenWorthShowing = 1024L * 1024 * 1024;
    private static readonly TimeSpan OneNight = TimeSpan.FromHours(20);

    private sealed record Drive(Snapshot Check, FolderNode Tree);

    private readonly Dictionary<string, Drive> _drives = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private string[] _roots = [];
    private FolderNode? _here;
    private Spot? _picked;
    private bool _syncing;

    public MapView()
    {
        InitializeComponent();
        Map.Picked += s => Pick(s);
        Map.Opened += Open;
        Map.WentUp += GoUp;
        Map.Hovered += s => Describe(s ?? _picked);
        _typing.Tick += (_, _) =>
        {
            _typing.Stop();
            FillList();
        };
        Describe(null);
    }

    /// <summary>Runs a scan with the window's progress bar. Null when stopped, or when another scan is running.</summary>
    public Func<string, Func<IProgress<ScanProgress>, CancellationToken, Task<Snapshot?>>, Task<Snapshot?>> RunScan { get; set; } = (_, _) => Task.FromResult<Snapshot?>(null);

    public event Action? Changed;

    private string? Root => _here is null ? null : Path.GetPathRoot(_here.Path);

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
        if (Root is not null && Root.Equals(check.Drive, StringComparison.OrdinalIgnoreCase) && _here is not null) Show(_drives[check.Drive].Tree.Nearest(_here.Path));
        else ShowChips();
    }

    public async Task GoToAsync(string path)
    {
        var root = Path.GetPathRoot(path) ?? path;
        if (!_drives.ContainsKey(root))
        {
            if (await Task.Run(() => Settings.Snapshots.Load(root, 1).FirstOrDefault()) is { } saved) _drives[root] = new(saved, saved.ToTree());
            else if (await ScanDriveAsync(root) is null)
            {
                ShowChips();
                return;
            }
        }
        Visit(_drives[root].Tree.Nearest(path));
        if (_here is not null && !_here.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) Map.Pick(path);
    }

    private async Task<Snapshot?> ScanDriveAsync(string root)
    {
        if (_here is null) EmptyText.Text = $"Reading {Words.Letter(root)} for the first time.\nAfter this it opens instantly.";
        var check = await RunScan($"Reading {Words.Letter(root)}", async (progress, cancel) => await NightWatch.CheckAsync(new DriveInfo(root), progress, cancel));
        if (check is not null) _drives[root] = new(check, check.ToTree());
        else if (_here is null) EmptyText.Text = "Pick a drive above to start.";
        return check;
    }

    // ---- Moving around ----

    private void Visit(FolderNode node)
    {
        if (_here is not null && _here.Path != node.Path)
        {
            _back.Push(_here.Path);
            _forward.Clear();
        }
        Show(node);
    }

    private void Show(FolderNode node)
    {
        var from = _here?.Path;
        _here = node;
        EmptyText.Text = node.TotalBytes == 0 ? "This folder is empty." : "";
        if (Search.Text.Length > 0) Search.Clear();
        ShowMap();
        FillList();
        Pick(null);
        // Coming back up, keep the folder you were in outlined so you don't lose your place.
        if (from is not null && from != node.Path && Spot.IsAtOrInside(from, node.Path)) Map.Pick(from);

        var trail = new List<FolderNode>();
        for (var n = node; n is not null; n = n.Parent) trail.Insert(0, n);
        Crumbs.ItemsSource = trail;
        BackButton.IsEnabled = _back.Count > 0;
        ForwardButton.IsEnabled = _forward.Count > 0;
        UpButton.IsEnabled = node.Parent is not null;
        RescanButton.Content = node.Parent is null ? "Rescan drive" : "Rescan this folder";
        ShowChips();
    }

    private void ShowMap() => Map.Show(_here, Calm.IsChecked == true ? 1 : Deep.IsChecked == true ? 4 : 2);

    private void ShowChips() => DriveChips.ItemsSource = _roots.Select(r => new DriveInfo(r)).Where(d => d.IsReady)
        .Select(d => new DriveChip(d.Name, $"{Words.Letter(d.Name)}  {Words.Size(d.TotalFreeSpace)} free", d.Name.Equals(Root, StringComparison.OrdinalIgnoreCase))).ToList();

    private void Open(Spot spot)
    {
        if (spot.Folder is not null) Visit(spot.Folder);
        else if (spot.File is not null) ShowInExplorer(spot);
    }

    private void GoUp()
    {
        if (_here?.Parent is { } parent) Visit(parent);
    }

    private void Step(Stack<string> from, Stack<string> to)
    {
        if (_here is null || !from.TryPop(out var path) || !_drives.TryGetValue(Path.GetPathRoot(path) ?? path, out var drive)) return;
        to.Push(_here.Path);
        Show(drive.Tree.Nearest(path));
    }

    // ---- The list ----

    private void FillList()
    {
        if (_here is null || Root is null || !_drives.TryGetValue(Root, out var drive)) return;
        var words = Search.Text.Trim();
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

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
            spots = [.. _here.Everything().SelectMany(f => f.BigFiles.Select(b => Spot.For(f, b, _here.TotalBytes))).OrderByDescending(s => s.Bytes).Take(LongestList)];
            note = drive.Check.Files is null ? "Rescan the drive once to see its big files." : spots.Count == 0 ? "No files over 20 MB in here." : null;
        }
        else if (GrewList.IsChecked == true)
        {
            (spots, note) = Grew(drive);
        }
        else
        {
            spots = Spot.Inside(_here);
            if (_here.Parent is null) AddHidden(spots, drive.Check);
        }

        _syncing = true;
        List.ItemsSource = spots;
        _syncing = false;
        ListNote.Text = note;
        ListNote.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;

        bool Matches(string name) => name.Contains(words, StringComparison.CurrentCultureIgnoreCase);
    }

    private static void AddHidden(List<Spot> spots, Snapshot check)
    {
        var hidden = check.TotalBytes - check.FreeBytes - check.Folders.GetValueOrDefault(check.Drive);
        if (hidden >= HiddenWorthShowing) spots.Add(new("Hidden by Windows", hidden, 0, Palette.Rest) { Where = "Needs admin rights to read" });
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

        _syncing = true;
        List.SelectedItem = spot?.Path is null ? null : List.Items.OfType<Spot>().FirstOrDefault(s => s.Path is { } path && Spot.IsAtOrInside(spot.Path, path));
        if (List.SelectedItem is not null) List.ScrollIntoView(List.SelectedItem);
        _syncing = false;
    }

    private void Describe(Spot? spot)
    {
        PickedName.Text = spot is not null ? $"{spot.Name}  {Words.Size(spot.Bytes)}"
            : _here is null ? "" : $"{(_here.Parent is null ? Words.Letter(_here.Name) : _here.Name)}  {Words.Size(_here.TotalBytes)}";
        PickedPath.Text = spot is null ? _here is null || Root is null || !_drives.TryGetValue(Root, out var drive) ? "" : $"Checked {Words.When(drive.Check.TakenAt)}. Click to pick, double-click or scroll to go in."
            : spot.Path ?? "Too small to draw one by one";

        var hasPath = _picked?.Path is not null;
        GoInButton.IsEnabled = _picked?.Folder is not null;
        ExplorerButton.IsEnabled = hasPath;
        BinButton.IsEnabled = hasPath && _picked is { IsProtected: false };
        BinButton.ToolTip = hasPath && !BinButton.IsEnabled ? "Windows or your programs need this" : null;
    }

    private static void ShowInExplorer(Spot spot) => Process.Start("explorer.exe", spot.File is not null ? $"/select,\"{spot.Path}\"" : $"\"{spot.Path}\"");

    private void MoveToBin(Spot spot)
    {
        if (spot.Path is not { } path || spot.IsProtected || Window.GetWindow(this) is not { } window) return;
        if (MessageBox.Show(window, $"Move {spot.Name} ({Words.Size(spot.Bytes)}) to the Recycle Bin?\n\n{path}\n\nYou can put it back until you empty the bin.", "Disco Daddy", MessageBoxButton.OKCancel, MessageBoxImage.None, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;

        RecycleBin.Send(new WindowInteropHelper(window).Handle, [path]);
        if (Directory.Exists(path) || File.Exists(path))
        {
            PickedPath.Text = "Some of it is still there. A program may be using it. Rescan to see what's left.";
            return;
        }
        if (spot.Folder is not null) spot.Folder.Parent?.Remove(spot.Folder);
        else if (spot.File is not null) spot.Owner?.Remove(spot.File);
        KeepChanges();
    }

    // The saved check has to match, or removed things would be back on the map next time.
    private void KeepChanges()
    {
        if (_here is null || Root is null || !_drives.TryGetValue(Root, out var drive)) return;
        var check = Snapshot.From(drive.Tree, drive.Check.TotalBytes, drive.Check.FreeBytes, drive.Check.TakenAt);
        _drives[Root] = drive with { Check = check };
        Settings.Snapshots.Save(check);
        Show(drive.Tree.Nearest(_here.Path));
        Changed?.Invoke();
    }

    private async Task RescanAsync()
    {
        if (_here is null || Root is not { } root) return;
        if (_here.Parent is null || !Directory.Exists(_here.Path))
        {
            if (await ScanDriveAsync(root) is not null) Show(_drives[root].Tree.Nearest(_here.Path));
            Changed?.Invoke();
            return;
        }

        var folder = _here;
        FolderNode? fresh = null;
        await RunScan($"Reading {folder.Name}", async (progress, cancel) =>
        {
            fresh = await Scanner.ScanAsync(folder.Path, progress, cancel);
            return null;
        });
        if (fresh is null) return;
        folder.Update(fresh);
        KeepChanges();
    }

    // ---- Events ----

    private void OnDriveChip(object sender, RoutedEventArgs e)
    {
        // Drawing the chip for the current drive ticks it too.
        if (((FrameworkElement)sender).DataContext is DriveChip { IsHere: false } chip) _ = GoToAsync(chip.Root);
    }

    private void OnCrumb(object sender, RoutedEventArgs e) => Visit((FolderNode)((FrameworkElement)sender).DataContext);

    private void OnDetail(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) ShowMap();
    }

    private void OnListKind(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        if (Search.Text.Length > 0) Search.Clear();
        FillList();
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _typing.Stop();
        _typing.Start();
    }

    private void OnListPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || List.SelectedItem is not Spot spot) return;
        _picked = spot;
        Map.Pick(spot.Path);
        Describe(spot);
    }

    private void OnListOpened(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && List.SelectedItem is Spot spot) Open(spot);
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
        else if (key == Key.Back) GoUp();
        else if (key == Key.Enter && _picked is not null && List.IsKeyboardFocusWithin) Open(_picked);
        else if (key == Key.Delete && _picked is not null) MoveToBin(_picked);
        else return false;
        return true;
    }
}
