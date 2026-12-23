using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SpaceDaddy.App;

/// <summary>Everything that can be set, except rules, which live on Tidy next to what they find.</summary>
public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        AboutText.Text = $"Space Daddy {typeof(SettingsPage).Assembly.GetName().Version?.ToString(2)}. Everything stays on this PC. It never goes online.";
        MakerText.Text = $"Made by {Credits.Maker}";
        RolesText.Text = string.Join(Environment.NewLine, Credits.Roles);
        SiteButton.Content = $"Visit {Credits.Maker}";
        CoffeeButton.Visibility = Credits.Coffee.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ThanksText.Text = Credits.Coffee.Length > 0 ? "Space Daddy is free. If it helped, a coffee is a lovely way to say thanks. Links open in your browser." : "Space Daddy is free. The link opens in your browser.";
    }

    public Settings Current { get; set; } = new([], []);

    /// <summary>Saves a change. False when it couldn't, and the person has been told.</summary>
    public Func<Func<Settings, Settings>, Task<bool>> Change { get; set; } = _ => Task.FromResult(false);

    public event Action<string, string?, Func<Task>?>? Said;
    public event Action<string>? DriveAdded;
    public event Action? DriveRemoved;

    /// <summary>The numbers for when to warn are different, so what's on screen may be too.</summary>
    public event Action? WarningsChanged;

    public event Action<string>? FileWanted;

    public event Action<string>? LinkWanted;

    public void Show(Settings settings, IReadOnlyList<DriveChoice> drives)
    {
        Current = settings;
        DriveList.ItemsSource = drives;
        TellToggle.IsChecked = settings.Notify;
        LowBox.Text = $"{settings.LowGB}";
        GrewBox.Text = $"{settings.GrewGB}";
        ErrorsButton.Visibility = File.Exists(Trouble.File) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Asking Windows takes a moment, so this only happens when the page is opened.</summary>
    public async Task ShowNightAsync()
    {
        NightToggle.IsChecked = await NightWatch.IsOnAsync();
        TellToggle.IsEnabled = NightToggle.IsChecked == true;
    }

    private async void OnDrive(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        var drive = (DriveChoice)box.DataContext;
        var isOn = box.IsChecked == true;
        if (!isOn && Current.Drives.Length == 1)
        {
            box.IsChecked = true;
            Said?.Invoke("Keep at least one drive on.", null, null);
            return;
        }
        if (!await Change(s => s.WithDrive(drive.Root, isOn)))
        {
            box.IsChecked = !isOn;
            return;
        }
        if (isOn) DriveAdded?.Invoke(drive.Root);
        else DriveRemoved?.Invoke();
    }

    private async void OnNight(object sender, RoutedEventArgs e)
    {
        var wanted = NightToggle.IsChecked == true;
        _ = wanted ? await NightWatch.TurnOnAsync() : await NightWatch.TurnOffAsync();
        await ShowNightAsync();
        if (NightToggle.IsChecked != wanted) Said?.Invoke("Windows wouldn't change the nightly check. Try again.", null, null);
    }

    private async void OnTell(object sender, RoutedEventArgs e)
    {
        var wanted = TellToggle.IsChecked == true;
        if (!await Change(s => s with { Notify = wanted })) TellToggle.IsChecked = !wanted;
    }

    private void OnNumberKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SaveNumbersAsync().Go();
    }

    private void OnNumber(object sender, KeyboardFocusChangedEventArgs e) => SaveNumbersAsync().Go();

    /// <summary>Anything that isn't a sensible number goes back to what it was.</summary>
    internal async Task SaveNumbersAsync()
    {
        var low = Number(LowBox, Current.LowGB);
        var grew = Number(GrewBox, Current.GrewGB);
        if (low == Current.LowGB && grew == Current.GrewGB) return;
        if (!await Change(s => s with { LowGB = low, GrewGB = grew })) return;
        WarningsChanged?.Invoke();
        Said?.Invoke("Saved.", null, null);
    }

    private static int Number(TextBox box, int now)
    {
        var number = int.TryParse(box.Text, out var typed) && typed is >= 1 and <= Settings.MostGB ? typed : now;
        box.Text = $"{number}";
        return number;
    }

    private void OnOpenFile(object sender, RoutedEventArgs e) => FileWanted?.Invoke(Settings.File);

    private void OnOpenErrors(object sender, RoutedEventArgs e) => FileWanted?.Invoke(Trouble.File);

    private void OnSite(object sender, RoutedEventArgs e) => LinkWanted?.Invoke(Credits.Site);

    private void OnCoffee(object sender, RoutedEventArgs e) => LinkWanted?.Invoke(Credits.Coffee);
}
