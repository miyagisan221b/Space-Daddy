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
    private static readonly TimeSpan OneNight = TimeSpan.FromHours(20);

    private Settings _settings = new([], []);
    private List<GrowthRow> _grew = [];
    private List<TidyRow> _tidy = [];
    private Action _next = () => { };
    private Func<Task>? _noticeAction;
    private readonly DispatcherTimer _noticeTime = new() { Interval = TimeSpan.FromSeconds(8) };
    private CancellationTokenSource? _busy;
    private bool _showingNight;

    public MainWindow()
    {
        InitializeComponent();
        MapPage.RunScan = RunScanAsync;
        MapPage.Rushing += Stars.Rush;
        MapPage.Changed += () => _ = RefreshOverviewAsync();
        MapPage.Moved += (name, bytes, binned) => SayMoved($"{name} ({Words.Size(bytes)})", binned);
        MapPage.RuleWanted += OnRuleWanted;
        _noticeTime.Tick += (_, _) => HideNotice();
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
            OverviewTab.IsChecked = true;
            Headline.Text = "The settings file has a typo";
            Subline.Text = "Nothing is lost. Fix it or delete it, then open Space Daddy again.";
            SuggestNext(Settings.File, "Open the file", () => Launch(Settings.File));
            return;
        }
        if (Settings.Snapshots.IsEmpty && _settings.ReadyDrives().FirstOrDefault() is { } first)
        {
            var wantsNightly = await WelcomeAsync(Words.Letter(first.Name));
            if (wantsNightly && !await NightWatch.TurnOnAsync()) Say("Windows wouldn't turn on the nightly check. You can try again on Overview.");
        }
        await MapPage.StartAsync(_settings.ReadyDrives().Select(d => d.Name).ToList());
        await RefreshOverviewAsync();
        await ShowNightAsync();
        await FindTidyAsync();
    }

    // ---- Overview ----

    private sealed record DriveState(DriveRow Row, Outlook Outlook, long FreeBytes, IReadOnlyList<Snapshot> History);

    private async Task RefreshOverviewAsync()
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
            : $"Since {Words.When(since)}. Pick one to see it.";
        GrewList.ItemsSource = _grew.Take(FirstFewGrowths).ToList();
        GrewMore.Content = $"Show {_grew.Count - FirstFewGrowths} more";
        GrewMore.Visibility = _grew.Count > FirstFewGrowths ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowNext(List<DriveState> drives)
    {
        var ready = _tidy.Sum(t => t.Bytes);
        var bin = RecycleBin.Size();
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

    private void ShowBin()
    {
        var size = RecycleBin.Size();
        BinPanel.Visibility = size >= WorthMentioning ? Visibility.Visible : Visibility.Collapsed;
        BinText.Text = $"Recycle Bin: {Words.Size(size)}";
    }

    private void ShowOnMap(string path)
    {
        MapTab.IsChecked = true;
        _ = MapPage.GoToAsync(path);
    }

    private void OnNext(object sender, RoutedEventArgs e) => _next();

    private void OnGrewMore(object sender, RoutedEventArgs e)
    {
        GrewList.ItemsSource = _grew;
        GrewMore.Visibility = Visibility.Collapsed;
    }

    private async void OnEmptyBin(object sender, RoutedEventArgs e)
    {
        RecycleBin.Empty(Handle);
        HideNotice();
        await RefreshOverviewAsync();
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
        {
            var last = await Task.Run(() => Settings.Snapshots.Load(drive.Name, 1).FirstOrDefault());
            if (await RunScanAsync($"Reading {Words.Letter(drive.Name)}", last?.FileCount ?? 0, async (progress, cancel) => await NightWatch.CheckAsync(drive, progress, cancel)) is not { } check) break;
            MapPage.Use(check);
        }
        await RefreshOverviewAsync();
    }

    private void OnDrive(object sender, RoutedEventArgs e) => ShowOnMap(Item<DriveRow>(sender).Root);

    private void OnGrew(object sender, RoutedEventArgs e) => ShowOnMap(Item<GrowthRow>(sender).Change.Path);

    // ---- Scanning ----

    private async Task<Snapshot?> RunScanAsync(string what, long expected, Func<IProgress<ScanProgress>, CancellationToken, Task<Snapshot?>> scan)
    {
        if (_busy is not null) return null;
        _busy = new CancellationTokenSource();
        CheckButton.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        BusyText.Text = what;
        BusyProgress.Value = 0;
        BusyProgress.IsIndeterminate = expected == 0;
        try
        {
            return await scan(new Progress<ScanProgress>(p => ShowProgress(what, p, expected)), _busy.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            _busy.Dispose();
            _busy = null;
            CheckButton.IsEnabled = true;
            BusyBar.Visibility = Visibility.Collapsed;
            BusyProgress.IsIndeterminate = false;
        }
    }

    private void ShowProgress(string what, ScanProgress so, long expected)
    {
        if (expected == 0)
        {
            BusyText.Text = $"{what}  {so.Files:N0} files so far";
            return;
        }
        // Measured against last time, so it can run over. Eight readers report at once, so an older report can arrive late.
        BusyProgress.Value = Math.Clamp(100.0 * so.Files / expected, BusyProgress.Value, 99);
        BusyText.Text = $"{what}  {Math.Floor(BusyProgress.Value)}%";
    }

    private void OnStop(object sender, RoutedEventArgs e) => _busy?.Cancel();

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
        TidyNote.Text = _tidy.Count == 0 ? "Folders show up here once they're older than your rules allow."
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
        var binned = still.Count > 0 ? RecycleBin.Send(Handle, [.. still.Select(c => c.Path)]) : [];
        var gone = still.Where(c => !RecycleBin.Exists(c.Path)).ToList();
        MapPage.TakeOut(gone.Select(c => c.Path));
        await FindTidyAsync();
        if (gone.Count == 0) Say("Nothing was moved. The folders are in use, or have changed since.");
        else SayMoved($"{(gone.Count == 1 ? "1 folder" : $"{gone.Count} folders")} ({Words.Size(gone.Sum(c => c.Bytes))})", binned);
    }

    // ---- Rules ----

    private void OnOpenSettings(object sender, RoutedEventArgs e) => Launch(Settings.File);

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
            else Say("Rule saved. Old folders will show up on Tidy.", "Show me", () =>
            {
                TidyTab.IsChecked = true;
                return Task.CompletedTask;
            });
        };
        ShowCover(editor);
    }

    private async Task<bool> ChangeRulesAsync(Func<Settings, Settings> change)
    {
        try
        {
            // Read again first, so changes made to the file by hand aren't lost.
            var changed = change(Settings.Load());
            changed.Save();
            _settings = changed;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Say(e is JsonException ? "That wasn't saved, because the settings file has a typo." : "That wasn't saved, because Windows wouldn't let Space Daddy change the settings file.", "Open the file", () =>
            {
                Launch(Settings.File);
                return Task.CompletedTask;
            });
            return false;
        }
        await FindTidyAsync();
        return true;
    }

    // ---- Messages ----

    private void SayMoved(string what, IReadOnlyList<Binned> binned)
    {
        if (binned.Count > 0) Say($"Moved {what} to the Recycle Bin.", "Undo", () => UndoAsync(binned));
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

    private void HideNotice()
    {
        _noticeTime.Stop();
        _noticeAction = null;
        Notice.Visibility = Visibility.Collapsed;
    }

    private void OnCloseNotice(object sender, RoutedEventArgs e) => HideNotice();

    private async void OnNotice(object sender, RoutedEventArgs e) => await RunNoticeAsync();

    private async Task RunNoticeAsync()
    {
        if (_noticeAction is not { } action) return;
        HideNotice();
        await action();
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
    }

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
            _ = RunNoticeAsync();
            return;
        }
        if (MapPage.IsVisible && MapPage.HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true;
    }

    private static void Launch(string file) => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });

    private static T Item<T>(object sender) => (T)((FrameworkElement)sender).DataContext;
}
