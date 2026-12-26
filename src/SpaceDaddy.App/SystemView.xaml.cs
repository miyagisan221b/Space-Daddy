using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDaddy.Core;
using Stretch = SpaceDaddy.Core.Stretch;

namespace SpaceDaddy.App;

/// <summary>One program in the list of what's using a PC the most.</summary>
public sealed record ProgramRow(string Name, string Value, string Other, double Share, Brush Colour);

/// <summary>How hard each PC is working. The dials and the table show the same PCs, with the details of the picked one beside them.</summary>
public partial class SystemView : UserControl
{
    private const int MostPrograms = 12;
    private const double RoomForCards = 1180;
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan BetweenPrograms = TimeSpan.FromSeconds(5);

    private enum Column { Name, Cpu, Gpu, Memory, Seen }

    private enum Span { Recent, Day, Week, Month, Year }

    private readonly ObservableCollection<PcVitals> _rows = [];
    private readonly DispatcherTimer _look = new() { Interval = BetweenLooks };
    private readonly DispatcherTimer _programTime = new() { Interval = BetweenPrograms };
    private LiveVitals? _live;
    private PcVitals? _picked;
    private Column _sort = Column.Name;
    private bool _isDown;
    private Span _span = Span.Recent;
    private bool _isListingPrograms;
    private bool _isLookingAtPrograms;
    private IReadOnlyList<ProgramUse> _programs = [];
    private int _turn;
    private bool _syncing;

    public static Brush CpuBrush { get; } = Palette.Solid(PcVitals.HueOf(Metric.Cpu), 0.9, 0.6, 1);
    public static Brush GpuBrush { get; } = Palette.Solid(PcVitals.HueOf(Metric.Gpu), 0.9, 0.66, 1);
    public static Brush MemoryBrush { get; } = Palette.Solid(PcVitals.HueOf(Metric.Memory), 0.78, 0.51, 1);

    public SystemView()
    {
        InitializeComponent();
        Table.ItemsSource = _rows;
        Dials.Picked += Pick;
        Dials.Opened += pc => StorageWanted?.Invoke(pc.Pc);
        _look.Tick += (_, _) => LookBackAsync().Go();
        _programTime.Tick += (_, _) => LookAtProgramsAsync().Go();
        IsVisibleChanged += (_, _) => Wake();
        SizeChanged += (_, _) => MakeRoom();
        ShowHeads();
    }

    public event Action<string>? StorageWanted;

    /// <summary>Someone turned on the readings of another PC.</summary>
    public event Action<PcVitals>? TurnOnWanted;

    /// <summary>Someone wants the history of a PC kept.</summary>
    public event Action<PcVitals>? KeepWanted;

    /// <summary>What has been turned on.</summary>
    public ReadingSettings Readings
    {
        get;
        set
        {
            field = value;
            ShowDetails();
            LookBackAsync().Go();
        }
    } = new();

    /// <summary>Reads saved history: which PC, from when to when, and whether hours will do.</summary>
    public Func<string, DateTime, DateTime, bool, Task<IReadOnlyList<Stretch>>> ReadPast { get; set; } = (_, _, _, _) => Task.FromResult<IReadOnlyList<Stretch>>([]);

    public Func<string, Task<IReadOnlyList<ProgramUse>>> LookAtPrograms { get; set; } = pc => Programs.LookAsync(pc);

    public PcVitals? Picked => _picked;

    public bool IsList
    {
        get => TablePanel.Visibility == Visibility.Visible;
        set
        {
            TablePanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Dials.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            MakeRoom();
            Sort();
            Mark();
        }
    }

    // In a small window the dials need the room more. The buttons along the top name the same PCs.
    private void MakeRoom()
    {
        var hasRoom = ActualWidth is 0 or >= RoomForCards;
        CardPanel.Visibility = IsList || !hasRoom ? Visibility.Collapsed : Visibility.Visible;
        ListColumn.Width = new(IsList || hasRoom ? 340 : 0);
    }

    public void Use(LiveVitals live)
    {
        _live = live;
        live.PcsChanged += ShowPcs;
        live.Changed += OnChanged;
        ShowPcs();
    }

    private void ShowPcs()
    {
        var pcs = _live?.Pcs ?? [];
        _syncing = true;
        CardList.ItemsSource = pcs;
        _syncing = false;
        Dials.Show(pcs);
        Sort();
        Pick(_picked is not null && pcs.Contains(_picked) ? _picked : pcs.FirstOrDefault());
    }

    private void OnChanged(PcVitals pc)
    {
        Dials.InvalidateVisual();
        Sort();
        if (pc != _picked) return;
        ShowDetails();
        if (_span == Span.Recent) ShowRecent();
    }

    public void Pick(PcVitals? pc)
    {
        var isSame = pc == _picked;
        _picked = pc;
        foreach (var each in _live?.Pcs ?? []) each.IsPicked = each == pc;
        Mark();
        Dials.Pick(pc);
        if (isSame) return;
        _programs = [];
        ShowDetails();
        LookBackAsync().Go();
        if (_isListingPrograms) LookAtProgramsAsync().Go();
    }

    private void Mark()
    {
        _syncing = true;
        CardList.SelectedItem = Table.SelectedItem = _picked;
        _syncing = false;
    }

    // Nothing is read for a page nobody is looking at.
    private void Wake()
    {
        _look.IsEnabled = IsVisible;
        _programTime.IsEnabled = IsVisible && _isListingPrograms;
        if (IsVisible) LookBackAsync().Go();
    }

    // ---- The table ----

    /// <summary>PCs with nothing to compare always go last, whichever way it's sorted.</summary>
    internal void Sort()
    {
        var pcs = _live?.Pcs ?? [];
        var inOrder = pcs.Select((pc, i) => (Pc: pc, At: i)).OrderBy(p => p.Pc.HasReading ? 0 : p.Pc.IsOff ? 2 : 1).ThenBy(p => ValueOf(p.Pc) is null);
        var sorted = (_isDown ? inOrder.ThenByDescending(p => ValueOf(p.Pc)) : inOrder.ThenBy(p => ValueOf(p.Pc))).ThenBy(p => p.At).Select(p => p.Pc).ToList();
        _syncing = true;
        for (var i = 0; i < sorted.Count; i++)
        {
            var at = _rows.IndexOf(sorted[i]);
            if (at < 0) _rows.Insert(i, sorted[i]);
            else if (at != i) _rows.Move(at, i);
        }
        while (_rows.Count > sorted.Count) _rows.RemoveAt(_rows.Count - 1);
        _syncing = false;
        var first = sorted.Find(p => !p.HasReading);
        foreach (var pc in sorted) pc.Heading = IsList && pc == first && pc != sorted[0] ? "No reading right now" : "";
    }

    private IComparable? ValueOf(PcVitals pc) => _sort switch
    {
        Column.Cpu => pc.ForSorting(Metric.Cpu),
        Column.Gpu => pc.ForSorting(Metric.Gpu),
        Column.Memory => pc.ForSorting(Metric.Memory),
        // To the minute, or PCs that are all live would swap places all the time.
        Column.Seen => pc.LastSeen is { } seen ? seen.UtcTicks / TimeSpan.TicksPerMinute : null,
        // This PC comes first, as it does everywhere else.
        _ => pc.Pc,
    };

    private void OnSort(object sender, RoutedEventArgs e) => SortBy(Enum.Parse<Column>((string)((Button)sender).Tag));

    private void SortBy(Column column)
    {
        // Names read best from A, and everything else from the busiest.
        (_isDown, _sort) = (column == _sort ? !_isDown : column != Column.Name, column);
        ShowHeads();
        Sort();
    }

    private void ShowHeads()
    {
        foreach (var (head, column, name) in new[] { (NameHead, Column.Name, "PC"), (CpuHead, Column.Cpu, "CPU"), (GpuHead, Column.Gpu, "GPU"), (MemoryHead, Column.Memory, "Memory"), (SeenHead, Column.Seen, "Updated") })
        {
            head.Content = column == _sort ? $"{name}  {(_isDown ? "\u2193" : "\u2191")}" : name;
            head.Foreground = column == _sort ? Palette.Bright : Palette.Quiet;
            System.Windows.Automation.AutomationProperties.SetName(head, column == _sort ? $"{name}, sorted {(_isDown ? "highest" : "lowest")} first" : $"Sort by {name}");
        }
        SortNote.Text = _sort is Column.Cpu or Column.Gpu or Column.Memory ? "Lines show the last 10 minutes. Sorted by the last 30 seconds, so rows don't jump about." : "Lines show the last 10 minutes.";
    }

    // ---- The details ----

    private void ShowDetails()
    {
        if (_picked is not { } pc) return;
        PcName.Text = pc.Name;
        StateDot.Fill = pc.StateInk;
        StateLine.Text = pc.IsLive && pc.SeenText.Length > 0 ? $"Live, updated {pc.SeenText}" : pc.State is PcState.Lost or PcState.Away ? $"{pc.StateText}. {pc.SeenText}" : pc.StateText;
        WorryLine.Text = pc.Worry;
        WorryLine.Visibility = pc.Worry.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var card in new[] { CpuCard, GpuCard, MemoryCard }) card.ShowNow(pc);

        // The past of a PC that's off can still be looked at.
        var isPast = pc.HasReading || Readings.Keeps(pc.Pc) || pc.Recent.Count > 0;
        WhyPanel.Visibility = pc.HasReading ? Visibility.Collapsed : Visibility.Visible;
        PastPanel.Visibility = !_isListingPrograms && isPast ? Visibility.Visible : Visibility.Collapsed;
        ProgramsPanel.Visibility = _isListingPrograms && pc.HasReading ? Visibility.Visible : Visibility.Collapsed;
        ProgramsButton.IsEnabled = pc.HasReading || _isListingPrograms;
        ProgramsButton.Content = _isListingPrograms ? "Back to charts" : "Top processes";
        WhyLine.Text = pc.IsOff ? $"See how hard {pc.Name} is working" : pc.State == PcState.Away ? $"{pc.Name} isn't answering. It may be off or asleep." : pc.Why;
        WhyMore.Text = pc.IsOff ? "Space Daddy reads its CPU, GPU and memory over SSH while this view is open. Nothing is installed there."
            : pc.State == PcState.Asking ? "" : "It keeps trying by itself.";
        WhyButton.Content = pc.IsOff ? "Turn on" : "Try again now";
        WhyButton.Visibility = pc.State == PcState.Asking ? Visibility.Collapsed : Visibility.Visible;

        var needsKeeping = _span != Span.Recent && !Readings.Keeps(pc.Pc);
        KeepPanel.Visibility = needsKeeping ? Visibility.Visible : Visibility.Collapsed;
        KeepLine.Text = pc.Pc.Length == 0 ? "This PC's history isn't being kept. Turn it on and a small recorder notes it each minute, even while Space Daddy is closed."
            : $"History isn't being kept for {pc.Name}. Turn it on and Space Daddy puts a small recorder there. It needs no admin rights, and turning it off removes it.";
    }

    private void ShowRecent()
    {
        if (_picked is not { } pc) return;
        var to = pc.IsLive && pc.Recent.Count > 0 ? pc.Recent[^1].TakenAt : DateTimeOffset.Now;
        foreach (var card in new[] { CpuCard, GpuCard, MemoryCard }) card.ShowPast([.. pc.Recent.Select(r => new Mark(r.TakenAt, PcVitals.Of(r, card.Metric)))], to - PcVitals.RecentTime, to, TimeSpan.FromSeconds(2));
    }

    /// <summary>Fills the charts for the time that's picked.</summary>
    internal async Task LookBackAsync()
    {
        var turn = ++_turn;
        if (_picked is not { } pc) return;
        if (_span == Span.Recent)
        {
            ShowRecent();
            return;
        }
        var to = DateTimeOffset.Now;
        var from = _span switch { Span.Day => to.AddDays(-1), Span.Week => to.AddDays(-7), Span.Month => to.AddMonths(-1), _ => to.AddYears(-1) };
        var hours = _span != Span.Day;
        var past = await ReadPast(pc.Pc, from.UtcDateTime, to.UtcDateTime, hours);
        // Something else was picked while this was reading.
        if (turn != _turn) return;
        foreach (var card in new[] { CpuCard, GpuCard, MemoryCard })
            card.ShowPast([.. past.Select(s => (s.Start, Level: card.Metric switch { Metric.Cpu => s.Cpu, Metric.Gpu => s.Gpu, _ => s.Memory })).Select(s => new Mark(s.Start, s.Level?.Average, s.Level?.Peak))],
                from, to, hours ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(1));
    }

    private void OnSpan(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        _span = Enum.Parse<Span>((string)((RadioButton)sender).Tag);
        ShowDetails();
        LookBackAsync().Go();
    }

    // ---- Top processes ----

    private void OnPrograms(object sender, RoutedEventArgs e) => ListPrograms(!_isListingPrograms);

    internal void ListPrograms(bool on)
    {
        _isListingPrograms = on;
        _programTime.IsEnabled = on && IsVisible;
        ShowDetails();
        if (on) LookAtProgramsAsync().Go();
    }

    private async Task LookAtProgramsAsync()
    {
        if (_picked is not { } pc) return;
        if (_programs.Count == 0)
        {
            ProgramList.ItemsSource = null;
            ProgramsNote.Text = $"Looking at {pc.Name}.";
        }
        // Another PC can take a while to answer, and asking twice wouldn't help.
        if (_isLookingAtPrograms || !pc.HasReading) return;
        _isLookingAtPrograms = true;
        var note = "";
        try
        {
            var found = await LookAtPrograms(pc.Pc.Length == 0 ? "" : pc.SshName);
            if (pc == _picked) _programs = found;
        }
        catch (OtherPcException e)
        {
            note = e.Message;
        }
        finally
        {
            _isLookingAtPrograms = false;
        }
        if (pc != _picked)
        {
            if (_isListingPrograms) LookAtProgramsAsync().Go();
            return;
        }
        ShowPrograms(note);
    }

    private void ShowPrograms(string problem = "")
    {
        var byMemory = ByMemory.IsChecked == true;
        ProgramsNote.Text = problem.Length > 0 ? problem : "Updates every few seconds. Processes with the same name are added together.";
        if (_programs.Count == 0) return;
        var total = Math.Max(1, _picked?.Now?.MemoryTotal ?? 1);
        ProgramList.ItemsSource = (byMemory ? _programs.OrderByDescending(p => p.Memory) : _programs.OrderByDescending(p => p.Cpu)).Take(MostPrograms).Select(p =>
        {
            var (cpu, memory, name) = ($"{p.Cpu:0.0}%", Words.Size(p.Memory), p.Count > 1 ? $"{p.Name} ({p.Count})" : p.Name);
            return byMemory ? new ProgramRow(name, memory, $"{cpu} CPU", Math.Clamp((double)p.Memory / total, 0, 1), MemoryBrush) : new ProgramRow(name, cpu, $"{memory} memory", p.Cpu / 100, CpuBrush);
        }).ToList();
    }

    private void OnProgramSort(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) ShowPrograms();
    }

    // ---- Events ----

    private void OnPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (((ListBox)sender).SelectedItem is PcVitals pc) Pick(pc);
        // One is always picked, so the details never go blank.
        else Mark();
    }

    private void OnOpened(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && (e.OriginalSource as FrameworkElement)?.DataContext is PcVitals pc) StorageWanted?.Invoke(pc.Pc);
    }

    private void OnStorage(object sender, RoutedEventArgs e)
    {
        if (_picked is not null) StorageWanted?.Invoke(_picked.Pc);
    }

    private void OnWhy(object sender, RoutedEventArgs e)
    {
        if (_picked is not { } pc) return;
        if (pc.IsOff) TurnOnWanted?.Invoke(pc);
        else _live?.TryAgain(pc);
    }

    private void OnKeep(object sender, RoutedEventArgs e)
    {
        if (_picked is not null) KeepWanted?.Invoke(_picked);
    }
}
