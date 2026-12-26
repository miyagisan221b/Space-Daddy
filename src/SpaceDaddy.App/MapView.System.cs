using System.Windows;
using System.Windows.Controls;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>The System view: how hard each PC is working, in place of what's taking up its space.</summary>
public partial class MapView
{
    // Stands for the System view in Back and Forward. No path starts like this.
    private const string InSystem = "system:";

    private bool _isSystem;
    private bool _isMarking;

    /// <summary>Reads every PC while the System view is on the screen.</summary>
    public LiveVitals Live { get; } = new();

    public bool IsShowingSystem => _isSystem;

    /// <summary>True while the window is minimised, when there's nobody to read for.</summary>
    public bool IsAsleep
    {
        get;
        set
        {
            field = value;
            WakeSystem();
        }
    }

    /// <summary>What has been turned on.</summary>
    public ReadingSettings Readings
    {
        get;
        set
        {
            SystemPage.Readings = field = value;
            ShowChips();
        }
    } = new();

    private void ConnectSystem()
    {
        SystemPage.Use(Live);
        SystemPage.StorageWanted += pc =>
        {
            if (HasPcs) ShowPc(pc);
            else ShowAllDrives();
        };
        PcChips.ItemsSource = Live.Pcs;
        Live.PcsChanged += () => PcChips.ItemsSource = Live.Pcs;
        IsVisibleChanged += (_, _) => WakeSystem();
    }

    public void ShowSystem()
    {
        if (_isSystem) return;
        if (_isOut || _here is not null)
        {
            _back.Push(WhereNow);
            _forward.Clear();
        }
        ComeToSystem();
    }

    private void ComeToSystem()
    {
        // Anything still loading shouldn't pull you back in.
        _turn++;
        (_isOut, _isSystem, _pc) = (true, true, null);
        HueChanged?.Invoke();
        _picked = null;
        EmptyText.Text = "";
        ShowChips();
        ShowLayers();
        ShowSteps();
    }

    // Goes back to what you were looking at before, if there was anything.
    private void LeaveSystem()
    {
        if (_back.Count > 0) Step(_back, _forward);
        // The drive it was in may have gone since.
        if (_isSystem) ShowAllDrives();
    }

    private void ShowSystemLayer(bool isList)
    {
        var storage = _isSystem ? Visibility.Collapsed : Visibility.Visible;
        SidePanel.Visibility = BottomBar.Visibility = DriveChips.Visibility = storage;
        CrumbBar.Visibility = isList ? Visibility.Collapsed : storage;
        SystemPage.IsList = isList;
        SystemPage.Visibility = PcChips.Visibility = _isSystem ? Visibility.Visible : Visibility.Collapsed;
        _isMarking = true;
        (_isSystem ? SystemChoice : StorageChoice).IsChecked = true;
        _isMarking = false;
        WakeSystem();
    }

    private void WakeSystem() => Live.Run(_isSystem && IsVisible && !IsAsleep);

    private void OnAbout(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _isMarking) return;
        if (sender == SystemChoice) ShowSystem();
        else LeaveSystem();
    }

    private void OnPcChip(object sender, RoutedEventArgs e) => SystemPage.Pick((PcVitals)((FrameworkElement)sender).DataContext);
}
