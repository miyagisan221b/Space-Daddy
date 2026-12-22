using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Adds or changes one rule, and shows what it would offer right now.</summary>
public partial class RuleEditor : UserControl
{
    private const int UsualKeep = 14;
    private const int NamesToShow = 3;
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(400);

    private readonly HashSet<string> _taken;
    private CancellationTokenSource? _looking;
    private bool _filling = true;
    private bool _named;

    /// <param name="taken">Names of the other rules. Two rules can't share one.</param>
    public RuleEditor(KeepRule? rule, IEnumerable<string> taken)
    {
        InitializeComponent();
        _taken = new(taken, StringComparer.OrdinalIgnoreCase);
        _named = !string.IsNullOrEmpty(rule?.Name);
        Heading.Text = _named ? "Change this rule" : "New rule";
        FolderBox.Text = rule?.Folder ?? "";
        var match = rule?.Match ?? KeepRule.Everything;
        SomeChoice.IsChecked = match != KeepRule.Everything;
        MatchBox.Text = match == KeepRule.Everything ? "" : match;
        DaysBox.Text = $"{rule?.KeepDays ?? UsualKeep}";
        FilesBox.IsChecked = rule?.LooseFiles == true;
        KeepBox.Text = string.Join(Environment.NewLine, rule?.AlwaysKeep ?? []);
        NameBox.Text = _named ? rule?.Name : SuggestedName;
        _filling = false;
        _ = PreviewAsync();
    }

    /// <summary>The finished rule, or null when cancelled.</summary>
    public event Action<KeepRule?>? Done;

    public KeepRule Rule => new(NameBox.Text.Trim(), Folder, AllChoice.IsChecked == true ? KeepRule.Everything : MatchBox.Text.Trim(),
        int.TryParse(DaysBox.Text, out var days) ? days : 0, KeepBox.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), FilesBox.IsChecked == true);

    public string? Problem => Rule.Problem() ?? (Rule.Name.Length == 0 ? "Give the rule a name." : _taken.Contains(Rule.Name) ? "You already have a rule with that name." : null);

    // Explorer's "Copy as path" adds quotes.
    private string Folder => FolderBox.Text.Trim().Trim('"');

    private string SuggestedName => Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder));

    private async Task PreviewAsync()
    {
        _looking?.Cancel();
        var looking = _looking = new CancellationTokenSource();
        var problem = Problem;
        SaveButton.IsEnabled = problem is null;
        if (problem is not null)
        {
            PreviewText.Text = problem;
            return;
        }
        PreviewText.Text = "Looking at what's there now.";
        var rule = Rule;
        try
        {
            await Task.Delay(TypingPause, looking.Token);
            var isThere = await Task.Run(() => Directory.Exists(rule.Folder), looking.Token);
            var found = await Task.Run(() => RuleFinder.Find([rule], DateTime.Now, looking.Token), looking.Token);
            if (!looking.IsCancellationRequested) PreviewText.Text = isThere ? Describe(found, rule.LooseFiles) : "That folder isn't there right now. You can still save the rule, and it will wait.";
        }
        catch (OperationCanceledException)
        {
            // Something was typed, so a newer look has taken over.
        }
    }

    public static string Describe(IReadOnlyList<Clearable> found, bool hasFiles)
    {
        if (found.Count == 0) return $"Right now nothing in there is old enough.{(hasFiles ? "" : " Loose files are left alone.")}";
        var names = string.Join(", ", found.Take(NamesToShow).Select(f => Path.GetFileName(f.Path)));
        var more = found.Count > NamesToShow ? $" and {found.Count - NamesToShow} more" : "";
        return $"Right now it would offer {Words.Count(found)}, {Words.Size(found.Sum(f => f.Bytes))}: {names}{more}.";
    }

    private void Finish(KeepRule? rule)
    {
        _looking?.Cancel();
        Done?.Invoke(rule);
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (!_filling) _ = PreviewAsync();
    }

    private void OnFolder(object sender, TextChangedEventArgs e)
    {
        if (_filling) return;
        if (!_named)
        {
            _filling = true;
            NameBox.Text = SuggestedName;
            _filling = false;
        }
        _ = PreviewAsync();
    }

    private void OnMatch(object sender, TextChangedEventArgs e)
    {
        if (_filling) return;
        SomeChoice.IsChecked = true;
        _ = PreviewAsync();
    }

    private void OnName(object sender, TextChangedEventArgs e)
    {
        if (_filling) return;
        _named = NameBox.Text.Length > 0;
        _ = PreviewAsync();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Pick the folder to look in" };
        if (Directory.Exists(Folder)) dialog.InitialDirectory = Folder;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) FolderBox.Text = dialog.FolderName;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Finish(null);

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (Problem is null) Finish(Rule);
    }
}
