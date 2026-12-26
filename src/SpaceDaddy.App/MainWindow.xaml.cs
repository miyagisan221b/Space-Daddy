using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

public partial class MainWindow : Window
{
    private const int FirstFewGrowths = 3;
    private const long WorthMentioning = 1024L * 1024 * 1024;
    // A little short of the full time, because checks don't start on the dot.
    private static readonly TimeSpan OneNight = TimeSpan.FromHours(20);
    private static readonly TimeSpan OneWeek = TimeSpan.FromDays(7) - TimeSpan.FromHours(4);
    private static readonly TimeSpan OneMonth = TimeSpan.FromDays(30) - TimeSpan.FromHours(4);

    private static readonly TimeSpan BetweenAsking = TimeSpan.FromMinutes(5);

    private Settings _settings = new([], []);
    private DateTime _askedOtherPcs;
    private List<GrowthRow> _grew = [];
    private List<TidyRow> _tidy = [];
    private Action _next = () => { };
    private Func<Task>? _noticeAction;
    private readonly DispatcherTimer _noticeTime = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly ObservableCollection<ScanRow> _scans = [];
    private readonly Queue<(string Text, string Button, Func<Task> Action)> _waiting = new();
    private IReadOnlyList<DriveState> _drives = [];
    private List<DriveChoice>? _known;
    private string? _historyDrive;
    private int _refreshes;
    private long _binBytes;
    private bool _isEmptying;
    private bool _isSureToClose;
    private bool _hasStarted;

    public MainWindow()
    {
        InitializeComponent();
        if (Place.Load() is { } place) OpenAt(place);
        ScanList.ItemsSource = _scans;
        MapPage.RunScan = RunScanAsync;
        MapPage.RunJob = (what, expected, work) => RunJobAsync(what, expected, true, work);
        MapPage.Said += text => Say(text);
        MapPage.WontFit += (text, action) => Say(text, "Delete for good", action);
        MapPage.StillReading += SayReading;
        MapPage.FellBehind += drive => SayWhenFree($"A lot changed on {Words.Letter(drive)} at once, so some sizes may be out.", "Rescan drive", () => MapPage.ReadDriveAsync(drive));
        MapPage.Ready += drive => SayWhenFree($"{Words.Letter(drive)} is ready.", "Show me", () => ShowOnMapAsync(drive));
        MapPage.Ask = AskAsync;
        MapPage.DriveWanted += drive => AddDriveAsync(drive).Go();
        MapPage.SettingsWanted += () => SettingsTab.IsChecked = true;
        MapPage.OtherPcWanted += () =>
        {
            SettingsTab.IsChecked = true;
            // The page has to be laid out before it can scroll.
            Dispatcher.BeginInvoke(SettingsView.GoToOtherPc, DispatcherPriority.Input);
        };
        SettingsView.Change = ChangeAsync;
        SettingsView.Said += (text, button, action) => Say(text, button, action);
        SettingsView.DriveAdded += drive => OnDriveAddedAsync(drive).Go();
        SettingsView.DrivesFound += () => RefreshDrivesAsync().Go();
        SettingsView.DriveRemoved += () => OnDriveRemovedAsync().Go();
        SettingsView.WarningsChanged += () => RefreshOverviewAsync().Go();
        SettingsView.FileWanted += Launch;
        SettingsView.LinkWanted += Launch;
        ConnectReadings();
        MapPage.Rushing += Stars.Rush;
        MapPage.HueChanged += ShowSky;
        MapPage.Changed += () => RefreshOverviewAsync().Go();
        MapPage.Moved += (name, bytes, binned) => SayMoved($"{name} ({Words.Size(bytes)})", binned);
        MapPage.RuleWanted += OnRuleWanted;
        _noticeTime.Tick += (_, _) => CloseNotice();
        Loaded += async (_, _) => await StartAsync();
        Activated += (_, _) =>
        {
            RefreshBinAsync().Go();
            // A drive may have been plugged in or pulled out since.
            if (!_hasStarted) return;
            RefreshDrivesAsync(onlyIfChanged: true).Go();
            AskOtherPcsAsync().Go();
        };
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
            OverviewTab.IsChecked = true;
            Headline.Text = "The settings file has a typo";
            Subline.Text = "Nothing is lost. Fix it or delete it, then open Space Daddy again.";
            SuggestNext(Settings.File, "Open the file", () => Launch(Settings.File));
            return;
        }
        if (Settings.Snapshots.IsEmpty && _settings.ReadyDrives().FirstOrDefault() is { } first)
        {
            var wantsNightly = await WelcomeAsync(Words.Letter(first.Root));
            if (wantsNightly && !await NightWatch.TurnOnAsync()) Say("Windows wouldn't turn on the nightly check. You can try again in Settings.");
        }
        UseReadings();
        var place = Place.Load();
        MapPage.CurrentView = place?.View ?? "";
        await MapPage.StartAsync(_settings.ReadyDrives().Select(d => d.Root).ToList(), place?.Folder);
        if (place is { IsSystem: true }) MapPage.ShowSystem();
        _hasStarted = true;
        StartRecorderAsync().Go();
        await RefreshDrivesAsync();
        await FindTidyAsync();
        await AskOtherPcsAsync();
    }

    private void OpenAt(Place place)
    {
        var spot = place.Within(new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight));
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (spot.Left, spot.Top, spot.Width, spot.Height);
        if (place.IsFull) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_isSureToClose && _scans.Any(s => !s.IsReading))
        {
            e.Cancel = true;
            CloseAnywayAsync().Go();
            return;
        }
        if (e.Cancel || RestoreBounds.IsEmpty) return;
        // Closed before anything showed, so what was there last time is still the best guess.
        var folder = MapPage.CurrentFolder ?? Place.Load()?.Folder;
        new Place(RestoreBounds.Left, RestoreBounds.Top, RestoreBounds.Width, RestoreBounds.Height, WindowState == WindowState.Maximized, MapPage.CurrentView, folder, MapPage.IsShowingSystem).Save();
        MapPage.Live.Run(false);
    }

    private async Task CloseAnywayAsync()
    {
        if (Cover.Visibility == Visibility.Visible) return;
        if (!await AskAsync(new("Still deleting", "Closing now stops it part-way. What has gone already stays gone.", "Close anyway", true))) return;
        _isSureToClose = true;
        Close();
    }

    /// <summary>Someone opened the app again, or clicked its notification.</summary>
    public void ComeForward(bool toOverview)
    {
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        Activate();
        if (toOverview) OverviewTab.IsChecked = true;
    }

    // ---- Drives ----

    private async Task RefreshDrivesAsync(bool onlyIfChanged = false)
    {
        var settings = _settings;
        var (all, ready) = await Task.Run(() => (Drives.All(settings.Drives), settings.ReadyDrives().Select(d => d.Root).ToList()));
        if (onlyIfChanged && _known is not null && all.SequenceEqual(_known)) return;
        _known = all;
        SettingsView.Show(_settings, all);
        await MapPage.UseDrivesAsync(ready, [.. all.Where(d => !d.IsOn)]);
        await RefreshOverviewAsync();
    }

    /// <summary>Finds out how full the drives on other PCs are now, and which of those PCs are on.</summary>
    private async Task AskOtherPcsAsync()
    {
        if (DateTime.UtcNow - _askedOtherPcs < BetweenAsking || !_settings.Drives.Any(OtherPc.Is)) return;
        _askedOtherPcs = DateTime.UtcNow;
        await OtherPcs.RefreshAsync(_settings.Drives);
        await RefreshDrivesAsync();
        MapPage.ShowChips();
    }

    /// <summary>Starts watching a drive and shows it, which reads it if that's never been done.</summary>
    public async Task AddDriveAsync(string root)
    {
        if (!await ChangeAsync(s => s.WithDrive(root, true))) return;
        await RefreshDrivesAsync();
        await ShowOnMapAsync(root);
        await RefreshOverviewAsync();
    }

    private async Task OnDriveAddedAsync(string root)
    {
        await RefreshDrivesAsync();
        if (await MapPage.PrepareAsync(root)) Say($"{Words.Letter(root)} is on.", "Show me", () => ShowOnMapAsync(root));
        else SayReading(root);
    }

    private void SayReading(string root) => Say($"{Words.Letter(root)} is being read. You can keep looking around, and you'll get a message when it's ready.");

    private async Task OnDriveRemovedAsync()
    {
        foreach (var scan in _scans.Where(s => s.IsReading && !_settings.Drives.Contains(s.Drive, StringComparer.OrdinalIgnoreCase)).ToList()) scan.Stop();
        await RefreshDrivesAsync();
    }

    // ---- Overview ----

    private sealed record DriveState(DriveRow Row, Outlook Outlook, long FreeBytes, IReadOnlyList<Reading> History, DateTimeOffset? ComparedWith, IReadOnlyList<Change> Grew);

    private async Task RefreshOverviewAsync()
    {
        var turn = ++_refreshes;
        var since = GrewMonth.IsChecked == true ? OneMonth : GrewWeek.IsChecked == true ? OneWeek : OneNight;
        var settings = _settings;
        var bin = Task.Run(RecycleBin.Size);
        var drives = await Task.Run(() => settings.ReadyDrives().Select(d =>
        {
            var history = Settings.Snapshots.Readings(d.Root);
            var before = Settings.Snapshots.Before(d.Root, since);
            var latest = before is null ? null : Settings.Snapshots.Newest(d.Root);
            IReadOnlyList<Change> grew = before is null || latest is null ? [] : Growth.Grew(before, latest);
            var outlook = Forecast.For(d.Total, d.Free, DateTimeOffset.Now, history, settings.LowGB);
            var row = new DriveRow(d.Root, Words.Letter(d.Root), $"{Words.Size(d.Free)} free of {Words.Size(d.Total)}",
                d.UsedPercent, d.IsAway ? "Not answering" : Words.Describe(outlook), d.IsAway ? Palette.Quiet : Palette.For(outlook.Mood));
            return new DriveState(row, outlook, d.Free, history, before?.TakenAt, grew);
        }).ToList());
        // Something newer was asked for while this was reading.
        if (turn != _refreshes) return;
        _drives = drives;
        _binBytes = await bin;

        DriveList.ItemsSource = drives.Select(d => d.Row).ToList();
        ShowHeadline(drives);
        ShowHistory();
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
            Subline.Text = "Nothing needs you right now.";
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
        var compared = drives.Select(d => d.ComparedWith).OfType<DateTimeOffset>().ToList();
        var since = compared.Count == 0 ? default : compared.Min();
        _grew = [.. drives.SelectMany(d => d.Grew.Select(c => new GrowthRow(c, d.Row.Name))).OrderByDescending(g => g.Change.Bytes)];

        GrewNote.Text = compared.Count == 0 ? "This needs two checks to compare. Come back tomorrow."
            : _grew.Count == 0 ? $"Nothing big since {Words.When(since)}."
            : $"Since {Words.When(since)}. Pick one to see it.";
        GrewList.ItemsSource = _grew.Take(FirstFewGrowths).ToList();
        GrewMore.Content = $"Show {_grew.Count - FirstFewGrowths} more";
        GrewMore.Visibility = _grew.Count > FirstFewGrowths ? Visibility.Visible : Visibility.Collapsed;
    }

    // Starts on the drive that needs you most, until you pick one.
    private void ShowHistory()
    {
        var shown = _drives.FirstOrDefault(d => d.Row.Root == _historyDrive) ?? Worst([.. _drives]);
        HistoryDrives.ItemsSource = _drives.Select(d => new HistoryChoice(d.Row.Root, d.Row.Name, d == shown)).ToList();
        HistoryNote.Text = HistoryChart.Describe(shown?.History ?? []);
        History.Readings = shown?.History ?? [];
        History.Visibility = History.Readings.Count < 2 ? Visibility.Collapsed : Visibility.Visible;
        System.Windows.Automation.AutomationProperties.SetName(History, $"Free space on {shown?.Row.Name}. {HistoryNote.Text}");
    }

    private void OnHistoryDrive(object sender, RoutedEventArgs e)
    {
        _historyDrive = Item<HistoryChoice>(sender).Root;
        ShowHistory();
    }

    private void OnGrewSince(object sender, RoutedEventArgs e) => RefreshOverviewAsync().Go();

    private void ShowNext(List<DriveState> drives)
    {
        var ready = _tidy.Sum(t => t.Bytes);
        var bin = _binBytes;
        var worst = Worst(drives);
        if (ready >= WorthMentioning)
            SuggestNext($"{Words.Size(ready)} is past its keep-by date.", "See the list", () => TidyTab.IsChecked = true);
        else if (bin >= WorthMentioning)
            SuggestNext($"The Recycle Bin is holding {Words.Size(bin)}.", "Empty it", () => OnEmptyBin(this, new()));
        else if (worst is { Outlook.Mood: not Mood.Fine })
            SuggestNext($"See what's taking up {worst.Row.Name}", "Show me", () => ShowOnMap(worst.Row.Root));
        else
            SuggestNext("Nothing to do.", "Explore", () => MapTab.IsChecked = true);
    }

    private void SuggestNext(string text, string button, Action action)
    {
        NextText.Text = text;
        NextButton.Content = button;
        _next = action;
    }

    private async Task RefreshBinAsync()
    {
        _binBytes = await Task.Run(RecycleBin.Size);
        ShowBin();
    }

    private void ShowBin()
    {
        BinPanel.Visibility = _binBytes >= WorthMentioning ? Visibility.Visible : Visibility.Collapsed;
        BinText.Text = $"Recycle Bin: {Words.Size(_binBytes)}";
    }

    private void ShowOnMap(string path) => ShowOnMapAsync(path).Go();

    private Task ShowOnMapAsync(string path)
    {
        MapTab.IsChecked = true;
        return MapPage.GoToAsync(path);
    }

    private void OnNext(object sender, RoutedEventArgs e) => _next();

    private void OnGrewMore(object sender, RoutedEventArgs e)
    {
        GrewList.ItemsSource = _grew;
        GrewMore.Visibility = Visibility.Collapsed;
    }

    private async void OnEmptyBin(object sender, RoutedEventArgs e)
    {
        if (_isEmptying || !await AskAsync(new("Empty the Recycle Bin?", $"{Words.Size(_binBytes)} goes for good, from every drive. This can't be undone.", "Empty it", true))) return;
        _isEmptying = true;
        // An Undo for something in the bin won't work any more.
        HideNotice();
        var before = _binBytes;
        try
        {
            await RunJobAsync("Emptying the Recycle Bin", 0, false, (_, _) => RecycleBin.EmptyAsync());
        }
        finally
        {
            _isEmptying = false;
        }
        await RefreshOverviewAsync();
        MapPage.ShowChips();
        Say(_binBytes < before ? $"Emptied the Recycle Bin. {Words.Size(before - _binBytes)} is free again." : "Windows couldn't empty the Recycle Bin. Something in it may be in use.");
    }

    private async void OnCheck(object sender, RoutedEventArgs e)
    {
        CheckButton.IsEnabled = false;
        try
        {
            await Task.WhenAll(_settings.ReadyDrives().Select(d => MapPage.ReadDriveAsync(d.Root)).ToList());
        }
        finally
        {
            CheckButton.IsEnabled = true;
        }
    }

    private void OnDrive(object sender, RoutedEventArgs e) => ShowOnMap(Item<DriveRow>(sender).Root);

    private void OnGrew(object sender, RoutedEventArgs e) => ShowOnMap(Item<GrowthRow>(sender).Change.Path);

    // ---- Scanning ----

    /// <summary>Reads in the background, so everything else stays usable. Drives can be read at the same time, but each only once at a time.</summary>
    private async Task<Snapshot?> RunScanAsync(string drive, string what, long expected, Func<IProgress<ScanProgress>, CancellationToken, Task<Snapshot?>> scan)
    {
        if (_scans.Any(s => s.Drive.Equals(drive, StringComparison.OrdinalIgnoreCase))) return null;
        var row = new ScanRow(drive, what, expected);
        _scans.Add(row);
        ShowScans();
        try
        {
            var check = await scan(new Progress<ScanProgress>(row.Report), row.Stopped);
            if (check is not null && !await Task.Run(() => Settings.TrySave(check))) Say("There wasn't room to save this check. You can still look around, but it will have to be read again next time.");
            return check;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            _scans.Remove(row);
            ShowScans();
        }
    }

    /// <summary>Anything else that takes a while. It shows beside the drives being read, and nothing waits for it.</summary>
    private async Task RunJobAsync(string what, long expected, bool canStop, Func<IProgress<long>, CancellationToken, Task> work)
    {
        var row = new ScanRow("", what, expected, canStop);
        _scans.Add(row);
        ShowScans();
        try
        {
            await work(new Progress<long>(row.ReportDone), row.Stopped);
        }
        finally
        {
            _scans.Remove(row);
            ShowScans();
        }
    }

    private void ShowScans()
    {
        BusyBar.Visibility = _scans.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MapPage.BeingRead = [.. _scans.Where(s => s.IsReading).Select(s => s.Drive)];
    }

    private void OnStop(object sender, RoutedEventArgs e) => Item<ScanRow>(sender).Stop();

    // ---- Tidy ----

    private async Task FindTidyAsync()
    {
        TidyTitle.Text = "Checking your rules";
        TidyButton.Visibility = Visibility.Collapsed;
        RuleList.ItemsSource = _settings.Rules.Select(r => new RuleRow(r)).ToList();
        NoRules.Visibility = _settings.Rules.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var found = await Task.Run(() => RuleFinder.Find(_settings.Rules, DateTime.Now));
        _tidy = [.. found.GroupBy(f => f.RuleName).Select(g => new TidyRow(g.Key, [.. g])).OrderByDescending(t => t.Bytes)];
        foreach (var row in _tidy) row.PropertyChanged += (_, _) => ShowTidyButton();
        TidyList.ItemsSource = _tidy;
        TidyTitle.Text = _tidy.Count == 0 ? "Nothing to tidy" : $"{Words.Size(_tidy.Sum(t => t.Bytes))} is past its keep-by date";
        TidyNote.Text = _tidy.Count == 0 ? "Things show up here once they're older than your rules allow."
            : "Untick anything you want to keep. The rest goes to the Recycle Bin. The space comes back when you empty the bin.";
        ShowTidyButton();
        await RefreshOverviewAsync();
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
        var still = await Task.Run(() => chosen.Where(c => RuleFinder.StillClearable(c, _settings.Rules, DateTime.Now)).ToList());
        var result = new BinResult([], []);
        if (still.Count > 0) await RunJobAsync($"Moving {Words.Count(still)} to the Recycle Bin", 0, true, async (_, cancel) => result = await RecycleBin.SendAsync([.. still.Select(c => c.Path)], cancel));
        var gone = await Task.Run(() => still.Where(c => !RecycleBin.Exists(c.Path)).ToList());
        MapPage.TakeOut(gone.Select(c => c.Path));
        await FindTidyAsync();
        if (gone.Count > 0) SayMoved($"{Words.Count(gone)} ({Words.Size(gone.Sum(c => c.Bytes))})", result.Moved, result.WontFit.Count > 0 ? " The rest won't fit in it, so they're still here." : "");
        else Say(result.WontFit.Count > 0 ? "Nothing was moved. The Recycle Bin can't take them. You can delete them for good on Explore." : "Nothing was moved. They're in use, or have changed since.");
    }

    // ---- Rules ----

    private void OnAddRule(object sender, RoutedEventArgs e) => EditRule(null);

    private void OnChangeRule(object sender, RoutedEventArgs e) => EditRule(Item<RuleRow>(sender).Rule);

    private async void OnRemoveRule(object sender, RoutedEventArgs e)
    {
        var rule = Item<RuleRow>(sender).Rule;
        if (await ChangeRulesAsync(s => s.WithRule(rule.Name, null))) Say($"Removed the rule {rule.Name}.", "Undo", () => ChangeRulesAsync(s => s.WithRule(null, rule)));
    }

    // Asking twice for the same folder should change the first rule, not add another.
    private void OnRuleWanted(string folder) =>
        EditRule(_settings.Rules.FirstOrDefault(r => r.Match == KeepRule.Everything && folder.Equals(r.Folder, StringComparison.OrdinalIgnoreCase)) ?? new("", folder, KeepRule.Everything, 14));

    /// <param name="rule">Null, or one without a name, makes a new rule.</param>
    public void EditRule(KeepRule? rule)
    {
        var old = string.IsNullOrEmpty(rule?.Name) ? null : rule.Name;
        var editor = new RuleEditor(rule, _settings.Rules.Select(r => r.Name).Where(n => n != old));
        editor.Done += async made =>
        {
            ShowCover(null);
            if (made is null || !await ChangeRulesAsync(s => s.WithRule(old, made))) return;
            if (TidyTab.IsChecked == true) Say("Rule saved.");
            else Say("Rule saved. Old things will show up on Tidy.", "Show me", () =>
            {
                TidyTab.IsChecked = true;
                return Task.CompletedTask;
            });
        };
        ShowCover(editor);
    }

    private async Task<bool> ChangeRulesAsync(Func<Settings, Settings> change)
    {
        if (!await ChangeAsync(change)) return false;
        await FindTidyAsync();
        return true;
    }

    private Task<bool> ChangeAsync(Func<Settings, Settings> change)
    {
        try
        {
            // Read again first, so changes made to the file by hand aren't lost.
            var changed = change(Settings.Load());
            changed.Save();
            _settings = changed;
            SettingsView.Current = changed;
            UseReadings();
            return Task.FromResult(true);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Say(e is JsonException ? "That wasn't saved, because the settings file has a typo." : "That wasn't saved, because Windows wouldn't let Space Daddy change the settings file.", "Open the file", () =>
            {
                Launch(Settings.File);
                return Task.CompletedTask;
            });
            return Task.FromResult(false);
        }
    }

    // ---- Messages ----

    private void SayMoved(string what, IReadOnlyList<Binned> binned, string more = "")
    {
        if (binned.Count > 0) Say($"Moved {what} to the Recycle Bin.{more}", "Undo", () => UndoAsync(binned));
        else Say($"Removed {what}. Space Daddy can't undo this one.");
    }

    private async Task UndoAsync(IReadOnlyList<Binned> binned)
    {
        var back = await Task.Run(() => binned.Where(RecycleBin.PutBack).Select(b => b.Path).ToList());
        MapPage.PutBack(back);
        await FindTidyAsync();
        Say(back.Count == binned.Count ? "Put back where it was." : $"Put back {back.Count} of {binned.Count}. Look in the Recycle Bin for the rest.");
    }

    /// <summary>A message with something to press stays until it's closed. The rest fade by themselves.</summary>
    public void Say(string text, string? button = null, Func<Task>? action = null)
    {
        NoticeText.Text = text;
        NoticeButton.Content = button;
        NoticeButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        _noticeAction = action;
        Notice.Visibility = Visibility.Visible;
        _noticeTime.Stop();
        if (action is null) _noticeTime.Start();
    }

    /// <summary>Something unexpected went wrong. The details are already written down.</summary>
    public void SayProblem(Exception problem)
    {
        // On a full disk there may be no log to open.
        if (!File.Exists(Trouble.File)) Say(Trouble.Describe(problem));
        else Say(Trouble.Describe(problem), "See the details", () =>
        {
            Launch(Trouble.File);
            return Task.CompletedTask;
        });
    }

    /// <summary>For news nobody asked for just now. It waits its turn, so it can't take away an Undo.</summary>
    private void SayWhenFree(string text, string button, Func<Task> action)
    {
        _waiting.Enqueue((text, button, action));
        SayNext();
    }

    private void SayNext()
    {
        if (Notice.Visibility != Visibility.Visible && _waiting.TryDequeue(out var next)) Say(next.Text, next.Button, next.Action);
    }

    private void CloseNotice()
    {
        HideNotice();
        SayNext();
    }

    private void HideNotice()
    {
        _noticeTime.Stop();
        _noticeAction = null;
        Notice.Visibility = Visibility.Collapsed;
    }

    private void OnCloseNotice(object sender, RoutedEventArgs e) => CloseNotice();

    private async void OnNotice(object sender, RoutedEventArgs e) => await RunNoticeAsync();

    private async Task RunNoticeAsync()
    {
        if (_noticeAction is not { } action) return;
        HideNotice();
        await action();
        SayNext();
    }

    /// <summary>Asks about the nightly check before the first scan. True when it's wanted.</summary>
    public async Task<bool> WelcomeAsync(string firstDrive)
    {
        var answer = new TaskCompletionSource<bool>();
        var welcome = new Welcome(firstDrive);
        welcome.Started += nightly => answer.TrySetResult(nightly);
        ShowCover(welcome);
        var nightly = await answer.Task;
        ShowCover(null);
        return nightly;
    }

    private async Task<bool> AskAsync(Question question)
    {
        var answer = new TaskCompletionSource<bool>();
        var card = new AskCard(question);
        card.Answered += yes => answer.TrySetResult(yes);
        ShowCover(card);
        var isYes = await answer.Task;
        ShowCover(null);
        return isYes;
    }

    private void ShowCover(UIElement? content)
    {
        CoverCard.Child = content;
        Cover.Visibility = content is null ? Visibility.Collapsed : Visibility.Visible;
        if (content is not null) Dispatcher.BeginInvoke(() => content.MoveFocus(new(FocusNavigationDirection.First)), DispatcherPriority.Input);
    }

    // ---- Shared ----

    private void OnTab(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        MapPage.Visibility = MapTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        OverviewPage.Visibility = OverviewTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TidyPage.Visibility = TidyTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = SettingsTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (SettingsTab.IsChecked == true) SettingsView.ShowNightAsync().Go();
        ShowSky();
    }

    // The other pages are about every drive, so only Explore takes a drive's colour.
    private void ShowSky() => Stars.TintAsync(MapTab.IsChecked == true ? MapPage.Hue : null).Go();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Blends the title bar into the sky. Older Windows ignores it.
        var night = 0x000F0806;
        _ = DwmSetWindowAttribute(Handle, 35, ref night, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!SystemParameters.ClientAreaAnimation) return;
        var at = e.GetPosition(this);
        Stars.Lean(2 * at.X / ActualWidth - 1, 2 * at.Y / ActualHeight - 1);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // Keys belong to whatever is on top.
        if (Cover.IsVisible) return;
        if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && NoticeButton.Content is "Undo" && _noticeAction is not null && Keyboard.FocusedElement is not TextBoxBase)
        {
            e.Handled = true;
            RunNoticeAsync().Go();
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is >= Key.D1 and <= Key.D4)
        {
            e.Handled = true;
            new[] { MapTab, OverviewTab, TidyTab, SettingsTab }[e.Key - Key.D1].IsChecked = true;
            return;
        }
        if (MapPage.IsVisible && MapPage.HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true;
    }

    private static void Launch(string fileOrLink) => Process.Start(new ProcessStartInfo(fileOrLink) { UseShellExecute = true });

    private static T Item<T>(object sender) => (T)((FrameworkElement)sender).DataContext;
}
