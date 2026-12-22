using System.Windows;
using System.Windows.Controls;

namespace SpaceDaddy.App;

/// <summary>Shown once, before the first scan, because that's the only slow part.</summary>
public partial class Welcome : UserControl
{
    public Welcome(string firstDrive)
    {
        InitializeComponent();
        Plan.Text = $"First it reads how big everything on {firstDrive} is. That can take a minute or two. After this, it opens straight away.";
    }

    /// <summary>True when the nightly check was wanted.</summary>
    public event Action<bool>? Started;

    private void OnStart(object sender, RoutedEventArgs e) => Started?.Invoke(Nightly.IsChecked == true);
}
