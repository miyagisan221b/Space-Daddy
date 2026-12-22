using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using DiscoDaddy.Core;

namespace DiscoDaddy.App;

public partial class MainWindow : Window
{
    private const int MostBlocks = 11;
    private const int FirstFewGrowths = 3;
    private const long WorthMentioning = 1024L * 1024 * 1024;
    private static readonly TimeSpan OneNight = TimeSpan.FromHours(20);

    private readonly Dictionary<string, (FolderNode Tree, DateTimeOffset TakenAt)> _checks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<FolderNode> _back = new();
    private readonly Stack<FolderNode> _forward = new();
    private Settings _settings = new([], []);
    private FolderNode? _here;
    private List<GrowthRow> _grew = [];
    private List<TidyRow> _tidy = [];
    private Action _next = () => { };
    private CancellationTokenSource? _busy;
    private bool _opening;
    private bool _showingNight;

    public MainWindow()
    {
        InitializeComponent();
        Map.Picked += Open;
        Loaded += async (_, _) => await StartAsync();
        Activated += (_, _) => ShowBin();
    }

    private nint Handle => new WindowInteropHelper(this).Handle;

    private async Task StartAsync()
    {
        try
        {
            _settings = Settings.Load();
        }
        catch (JsonException)
        {
            Headline.Text = "The settings file has a typo";
            Subline.Text = "Nothing is lost. Fix it or delete it, then open Disco Daddy again.";
            SuggestNext(Settings.File, "Open the file", () => Launch(Settings.File));
            return;
        }
        await RefreshHomeAsync();
        await ShowNightAsync();
        await FindTidyAsync();
    }

    // ---- Home ----

    private sealed record DriveState(DriveRow Row, Outlook Outlook, long FreeBytes, IReadOnlyList<Snapshot> History);

    private async Task RefreshHomeAsync()
    {
        var drives = await Task.Run(() => _settings.ReadyDrives().Select(d =>
        {
            var history = Settings.Snapshots.Load(d.Name);
            var outlook = Forecast.For(d.TotalSize, d.TotalFreeSpace, DateTimeOffset.Now, history);
            var row = new DriveRow(d.Name, Words.Letter(d.Name), $"{Words.Size(d.TotalFreeSpace)} free of {Words.Size(d.TotalSize)}",
                100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize, Words.Describe(outlook), Palette.For(outlook.Mood));
            return new DriveState(row, outlook, d.TotalFreeSpace, history);
        }).ToList());

        DriveList.ItemsSource = drives.Select(d => d.Row).ToList();
        ShowHeadline(drives);
        ShowGrowth(drives);
        ShowNext(drives);
        ShowBin();
    }

    private void ShowHeadline(List<DriveState> drives)
    {
        var worst = Worst(drives);
        if (worst is null || worst.Outlook.Mood == Mood.Fine)
        {
            Headline.Text = "Your disks are fine";
            Subline.Text = drives.Any(d => d.History.Count > 0) ? "Nothing needs you right now." : "Take a first look and I'll start keeping track of what grows.";
            return;
        }
        Headline.Text = worst.Outlook.Mood == Mood.Act ? $"{worst.Row.Name} needs you soon" : $"Keep an eye on {worst.Row.Name}";
        Subline.Text = worst.Outlook.DaysLeft is { } days
            ? $"{Words.DaysLeft(days)} at this week's pace. It's losing {Words.Size(worst.Outlook.LostPerDay ?? 0)} a day."
            : $"{worst.Row.FreeText}.";
    }

    private static DriveState? Worst(List<DriveState> drives) =>
        drives.OrderByDescending(d => d.Outlook.Mood).ThenBy(d => d.Outlook.DaysLeft ?? int.MaxValue).ThenBy(d => d.FreeBytes).FirstOrDefault();

    private void ShowGrowth(List<DriveState> drives)
    {
        var since = DateTimeOffset.MaxValue;
        _grew = [];
        foreach (var drive in drives.Where(d => d.History.Count > 1))
        {
            var latest = drive.History[^1];
            var before = drive.History.LastOrDefault(s => latest.TakenAt - s.TakenAt >= OneNight) ?? drive.History[0];
            if (before.TakenAt < since) since = before.TakenAt;
            _grew.AddRange(Growth.Grew(before, latest).Select(c => new GrowthRow(c, drive.Row.Name)));
        }
        _grew = [.. _grew.OrderByDescending(g => g.Change.Bytes)];

        GrewNote.Text = since == DateTimeOffset.MaxValue ? "This needs two checks to compare. Come back tomorrow."
            : _grew.Count == 0 ? $"Nothing big since {Words.When(since)}."
            : $"Since {Words.When(since)}. Pick one to look inside.";
        GrewList.ItemsSource = _grew.Take(FirstFewGrowths).ToList();
        GrewMore.Content = $"Show {_grew.Count - FirstFewGrowths} more";
        GrewMore.Visibility = _grew.Count > FirstFewGrowths ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowNext(List<DriveState> drives)
    {
        var ready = _tidy.Sum(t => t.Bytes);
        var worst = Worst(drives);
        if (drives.All(d => d.History.Count == 0))
            SuggestNext("Take a first look at every drive. It only reads.", "Look now", () => OnCheck(this, new()));
        else if (ready >= WorthMentioning)
            SuggestNext($"{Words.Size(ready)} is past its keep-by date.", "See the list", () => TidyTab.IsChecked = true);
        else if (worst is { Outlook.Mood: not Mood.Fine })
            SuggestNext($"See what's taking up {worst.Row.Name}", $"Open {worst.Row.Name}", () => _ = GoToAsync(worst.Row.Root));
        else
            SuggestNext("Nothing to do. Go and enjoy yourself.", "Close", Close);
    }

    private void SuggestNext(string text, string button, Action action)
    {
        NextText.Text = text;
        NextButton.Content = button;
        _next = action;
    }

    private void ShowBin()
    {
        var size = RecycleBin.Size();
        BinPanel.Visibility = size >= WorthMentioning ? Visibility.Visible : Visibility.Collapsed;
        BinText.Text = $"The Recycle Bin is holding {Words.Size(size)}.";
    }

    private void OnNext(object sender, RoutedEventArgs e) => _next();

    private void OnGrewMore(object sender, RoutedEventArgs e)
    {
        GrewList.ItemsSource = _grew;
        GrewMore.Visibility = Visibility.Collapsed;
    }

    private void OnEmptyBin(object sender, RoutedEventArgs e)
    {
        RecycleBin.Empty(Handle);
        ShowBin();
    }

    private async void OnNightToggle(object sender, RoutedEventArgs e)
    {
        if (_showingNight) return;
        var wanted = NightToggle.IsChecked == true;
        _ = wanted ? await NightWatch.TurnOnAsync() : await NightWatch.TurnOffAsync();
        await ShowNightAsync();
        if (NightToggle.IsChecked != wanted) NightToggle.Content = "Windows wouldn't change the nightly check. Try again.";
    }

    private async Task ShowNightAsync()
    {
        var on = await NightWatch.IsOnAsync();
        _showingNight = true;
        NightToggle.IsChecked = on;
        _showingNight = false;
    }

    private async void OnCheck(object sender, RoutedEventArgs e)
    {
        foreach (var drive in _settings.ReadyDrives().ToList())
            if (!await ScanAsync(drive)) break;
        await RefreshHomeAsync();
    }

    private async Task<bool> ScanAsync(DriveInfo drive)
    {
        if (_busy is not null) return false;
        _busy = new CancellationTokenSource();
        CheckButton.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        var letter = Words.Letter(drive.Name);
        BusyText.Text = $"Looking through {letter}";
        try
        {
            var progress = new Progress<ScanProgress>(p => BusyText.Text = $"Looking through {letter}  {p.Files:N0} files, {Words.Size(p.Bytes)} so far");
            var check = await NightWatch.CheckAsync(drive, progress, _busy.Token);
            _checks[drive.Name] = (check.ToTree(), check.TakenAt);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            _busy.Dispose();
            _busy = null;
            CheckButton.IsEnabled = true;
            BusyBar.Visibility = Visibility.Collapsed;
        }
    }

    private void OnStop(object sender, RoutedEventArgs e) => _busy?.Cancel();

    private void OnDrive(object sender, RoutedEventArgs e) => _ = GoToAsync(Item<DriveRow>(sender).Root);

    private void OnGrew(object sender, RoutedEventArgs e) => _ = GoToAsync(Item<GrowthRow>(sender).Change.Path);

    // ---- Look around ----

    private async Task GoToAsync(string path)
    {
        _opening = true;
        LookTab.IsChecked = true;
        _opening = false;
        var root = Path.GetPathRoot(path) ?? path;
        if (!_checks.ContainsKey(root) && await Task.Run(() => Settings.Snapshots.Load(root, 1).FirstOrDefault()) is { } saved)
            _checks[root] = (saved.ToTree(), saved.TakenAt);
        if (!_checks.ContainsKey(root) && !await ScanAsync(new DriveInfo(root)))
        {
            LookTitle.Text = "Stopped. Pick a drive on Home to try again.";
            return;
        }

        var node = _checks[root].Tree;
        foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (node.Children.FirstOrDefault(c => c.Name.Equals(part, StringComparison.OrdinalIgnoreCase)) is not { } child) break;
            node = child;
        }
        Visit(node);
    }

    private void Visit(FolderNode node)
    {
        if (_here is not null && _here != node) _back.Push(_here);
        _forward.Clear();
        Show(node);
    }

    private void Show(FolderNode node)
    {
        _here = node;
        var things = ThingsIn(node);
        LookTitle.Text = $"{(node.Parent is null ? Words.Letter(node.Name) : node.Name)} holds {Words.Size(node.TotalBytes)}";
        LookNote.Text = $"Checked {Words.When(_checks[Path.GetPathRoot(node.Path) ?? node.Path].TakenAt)}";
        ThingList.ItemsSource = things;
        Map.Show(things);

        var trail = new List<FolderNode>();
        for (var n = node; n is not null; n = n.Parent) trail.Insert(0, n);
        Crumbs.ItemsSource = trail;
        BackButton.IsEnabled = _back.Count > 0;
        ForwardButton.IsEnabled = _forward.Count > 0;
        ExplorerButton.IsEnabled = true;
    }

    private static List<Thing> ThingsIn(FolderNode node)
    {
        var everything = node.Children.Select(c => (c.Name, Bytes: c.TotalBytes, Folder: (FolderNode?)c, File: (string?)null))
            .Concat(FilesIn(node.Path).Select(f => (f.Name, Bytes: f.Length, Folder: (FolderNode?)null, File: (string?)f.FullName)))
            .Where(t => t.Bytes > 0).OrderByDescending(t => t.Bytes).ToList();
        double total = Math.Max(1, node.TotalBytes);

        var things = everything.Take(MostBlocks).Select((t, i) => new Thing(t.Name, t.Bytes, 100 * t.Bytes / total, Palette.Block(i), t.Folder, t.File)).ToList();
        var rest = node.TotalBytes - things.Sum(t => t.Bytes);
        if (rest > 0) things.Add(new("Everything smaller", rest, 100 * rest / total, Palette.Rest, null, null));

        if (node.Parent is null)
        {
            var drive = new DriveInfo(node.Name);
            var hidden = drive.TotalSize - drive.TotalFreeSpace - node.TotalBytes;
            if (hidden >= WorthMentioning) things.Add(new("Hidden by Windows", hidden, 100 * hidden / total, Palette.Rest, null, null));
        }
        return [.. things.OrderByDescending(t => t.Bytes)];
    }

    private static FileInfo[] FilesIn(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).GetFiles();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            // Locked, or gone since the scan. The folder totals still show.
            return [];
        }
    }

    private void Open(Thing thing)
    {
        if (thing.Folder is not null) Visit(thing.Folder);
        else if (thing.File is not null) Process.Start("explorer.exe", $"/select,\"{thing.File}\"");
    }

    private void OnThing(object sender, RoutedEventArgs e) => Open(Item<Thing>(sender));

    private void OnCrumb(object sender, RoutedEventArgs e) => Visit(Item<FolderNode>(sender));

    private void OnExplorer(object sender, RoutedEventArgs e)
    {
        if (_here is not null) Process.Start("explorer.exe", $"\"{_here.Path}\"");
    }

    private void OnBack(object sender, RoutedEventArgs e) => Step(_back, _forward);

    private void OnForward(object sender, RoutedEventArgs e) => Step(_forward, _back);

    private void Step(Stack<FolderNode> from, Stack<FolderNode> to)
    {
        if (_here is null || !from.TryPop(out var node)) return;
        to.Push(_here);
        Show(node);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (LookView.Visibility != Visibility.Visible) return;
        if (e.ChangedButton == MouseButton.XButton1) Step(_back, _forward);
        if (e.ChangedButton == MouseButton.XButton2) Step(_forward, _back);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (LookView.Visibility != Visibility.Visible) return;
        var alt = Keyboard.Modifiers == ModifierKeys.Alt;
        if (e.Key == Key.Back || (alt && e.SystemKey == Key.Left)) Step(_back, _forward);
        else if (alt && e.SystemKey == Key.Right) Step(_forward, _back);
        else return;
        e.Handled = true;
    }

    // ---- Tidy ----

    private async Task FindTidyAsync()
    {
        TidyTitle.Text = "Checking your rules";
        TidyButton.Visibility = Visibility.Collapsed;
        RuleList.ItemsSource = _settings.Rules.Length == 0
            ? ["No rules yet."]
            : _settings.Rules.Select(r => $"{r.Name}: keep {r.KeepDays} days. {r.Folder}{Path.DirectorySeparatorChar}{r.Match}").ToList();

        var found = await Task.Run(() => RuleFinder.Find(_settings.Rules, DateTime.Now));
        _tidy = [.. found.GroupBy(f => f.RuleName).Select(g => new TidyRow(g.Key, [.. g])).OrderByDescending(t => t.Bytes)];
        foreach (var row in _tidy) row.PropertyChanged += (_, _) => ShowTidyButton();
        TidyList.ItemsSource = _tidy;
        TidyTitle.Text = _tidy.Count == 0 ? "Nothing to tidy" : $"{Words.Size(_tidy.Sum(t => t.Bytes))} is past its keep-by date";
        TidyNote.Text = _tidy.Count == 0 ? "Folders show up here once they're older than your rules allow."
            : "Untick anything you want to keep. The rest goes to the Recycle Bin, so you can undo it. The space comes back when you empty the bin.";
        ShowTidyButton();
        if (_busy is null) await RefreshHomeAsync();
    }

    private void ShowTidyButton()
    {
        var chosen = _tidy.Where(t => t.Chosen).SelectMany(t => t.Items).ToList();
        TidyButton.Visibility = _tidy.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        TidyButton.IsEnabled = chosen.Count > 0;
        TidyButton.Content = chosen.Count == 0 ? "Nothing ticked" : $"Move {Words.Size(chosen.Sum(c => c.Bytes))} to the Recycle Bin";
    }

    private async void OnTidy(object sender, RoutedEventArgs e)
    {
        var chosen = _tidy.Where(t => t.Chosen).SelectMany(t => t.Items).ToList();
        TidyButton.IsEnabled = false;
        var still = await Task.Run(() => chosen.Where(c => RuleFinder.StillClearable(c, _settings.Rules, DateTime.Now)).Select(c => c.Path).ToList());
        if (still.Count > 0) RecycleBin.Send(Handle, still);
        await FindTidyAsync();
    }

    private void OnEditRules(object sender, RoutedEventArgs e) => Launch(Settings.File);

    // ---- Shared ----

    private void OnTab(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        HomeView.Visibility = HomeTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LookView.Visibility = LookTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TidyView.Visibility = TidyTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (LookTab.IsChecked == true && _here is null && !_opening && _settings.Drives.Length > 0) _ = GoToAsync(_settings.Drives[0]);
    }

    private static void Launch(string file) => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });

    private static T Item<T>(object sender) => (T)((FrameworkElement)sender).DataContext;
}
