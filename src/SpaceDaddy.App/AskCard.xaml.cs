using System.Windows;
using System.Windows.Controls;

namespace SpaceDaddy.App;

/// <param name="IsForGood">It can't be undone, so the button is red.</param>
public sealed record Question(string Title, string Detail, string Yes, bool IsForGood = false);

/// <summary>Asks before doing something. Cancel comes first, so pressing Enter by accident is safe.</summary>
public partial class AskCard : UserControl
{
    public AskCard(Question question)
    {
        InitializeComponent();
        Title.Text = question.Title;
        Detail.Text = question.Detail;
        YesButton.Content = question.Yes;
        if (question.IsForGood) YesButton.SetResourceReference(StyleProperty, "Danger");
    }

    public event Action<bool>? Answered;

    private void OnNo(object sender, RoutedEventArgs e) => Answered?.Invoke(false);

    private void OnYes(object sender, RoutedEventArgs e) => Answered?.Invoke(true);
}
