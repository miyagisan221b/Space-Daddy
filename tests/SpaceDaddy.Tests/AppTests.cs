using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class RecycleBinTests
{
    // Uses the real Recycle Bin, with tiny files that are taken straight back out.
    [Fact]
    public async Task Undo_puts_folders_and_files_back_as_they_were()
    {
        using var temp = new TempFolder();
        temp.File(@"old\deep\a.bin", 300);
        temp.File("b.bin", 20);
        var folder = Path.Combine(temp.Path, "old");
        var file = Path.Combine(temp.Path, "b.bin");

        var binned = (await RecycleBin.SendAsync([folder, file])).Moved;
        Assert.False(RecycleBin.Exists(folder) || RecycleBin.Exists(file));
        Assert.Equal(2, binned.Count);
        Assert.All(binned, b => Assert.True(RecycleBin.PutBack(b)));

        Assert.Equal(300, new FileInfo(Path.Combine(folder, "deep", "a.bin")).Length);
        Assert.Equal(20, new FileInfo(file).Length);
        Assert.All(binned, b => Assert.False(RecycleBin.Exists(b.Content) || RecycleBin.Exists(b.Note)));
        Assert.All(binned, b => Assert.False(RecycleBin.PutBack(b)));
    }

    // Windows deletes these for good without a word, so they must never get as far as Windows.
    [Fact]
    public async Task Leaves_alone_what_the_bin_cannot_take()
    {
        using var temp = new TempFolder();
        temp.File(@"big\a.bin", 60);
        temp.File(@"big\deep\b.bin", 60);
        temp.File("small.bin", 60);
        var big = Path.Combine(temp.Path, "big");
        var small = Path.Combine(temp.Path, "small.bin");

        var result = await RecycleBin.SendAsync([big, small], _ => 100);
        Assert.Equal([big], result.WontFit);
        Assert.True(File.Exists(Path.Combine(big, "deep", "b.bin")));
        var moved = Assert.Single(result.Moved);
        Assert.True(RecycleBin.PutBack(moved));

        Assert.Equal([small], (await RecycleBin.SendAsync([small], _ => 0)).WontFit);
        Assert.True(File.Exists(small));
    }

    [Fact]
    public void Knows_how_much_the_bin_takes()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory)!;
        Assert.InRange(BinLimit.Of(Environment.SystemDirectory), 0, new DriveInfo(root).TotalSize);
    }

    // These get handed to Windows to open, so they must be web pages and nothing else.
    [Fact]
    public void Credits_only_link_to_web_pages() =>
        Assert.All(new[] { Credits.Site, Credits.Coffee }.Where(l => l.Length > 0), l => Assert.Equal(Uri.UriSchemeHttps, new Uri(l).Scheme));

    [Fact]
    public async Task Undo_never_replaces_something_newer()
    {
        using var temp = new TempFolder();
        temp.File("a.bin", 10);
        var file = Path.Combine(temp.Path, "a.bin");
        var binned = Assert.Single((await RecycleBin.SendAsync([file])).Moved);
        temp.File("a.bin", 99);

        Assert.False(RecycleBin.PutBack(binned));
        Assert.Equal(99, new FileInfo(file).Length);

        File.Delete(file);
        Assert.True(RecycleBin.PutBack(binned));
        Assert.Equal(10, new FileInfo(file).Length);
    }

    [Fact]
    public void Someone_else_using_the_bin_does_not_cost_you_the_undo()
    {
        using var temp = new TempFolder();
        temp.File("note", 40);
        var note = Path.Combine(temp.Path, "note");
        Assert.Null(RecycleBin.ReadNoteAt(note + " that has gone"));
        using var inUse = File.Open(note, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Null(RecycleBin.ReadNoteAt(note));
    }

    [Fact]
    public void Reads_new_and_old_notes_and_ignores_nonsense()
    {
        var path = Encoding.Unicode.GetBytes("C:\\Stuff\\\u00e9t\u00e9\0");
        byte[] header = [.. new byte[16]];
        Assert.Equal("C:\\Stuff\\\u00e9t\u00e9", RecycleBin.ReadNote([.. BitConverter.GetBytes(2L), .. header, .. BitConverter.GetBytes(path.Length / 2), .. path]));
        Assert.Equal("C:\\Stuff\\\u00e9t\u00e9", RecycleBin.ReadNote([.. BitConverter.GetBytes(1L), .. header, .. path, .. new byte[100]]));
        Assert.Null(RecycleBin.ReadNote([1, 2, 3]));
        Assert.Null(RecycleBin.ReadNote([.. BitConverter.GetBytes(9L), .. header, .. path]));
    }
}

public class LookTests
{
    // Menus and tooltips take their font from the button they belong to. With the icon font on it, words came out as boxes.
    [Fact]
    public void Icon_buttons_keep_the_icon_font_to_the_icon() => Sta.Run(() =>
    {
        var look = (ResourceDictionary)Application.LoadComponent(new("/SpaceDaddy;component/Look.xaml", UriKind.Relative));
        var button = new Button { Style = (Style)look["Icon"], Content = "\uE710" };
        button.Measure(new(100, 100));
        button.Arrange(new(0, 0, 36, 34));

        var icon = Assert.Single(Inside(button).OfType<TextBlock>());
        Assert.Equal("\uE710", icon.Text);
        Assert.Contains("Icons", icon.FontFamily.Source);
        Assert.Equal(new Button().FontFamily, button.FontFamily);
    });

    private static IEnumerable<DependencyObject> Inside(DependencyObject at) =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(at)).Select(i => VisualTreeHelper.GetChild(at, i)).SelectMany(c => Inside(c).Prepend(c));
}

public class SettingsTests
{
    private static readonly KeepRule A = new("A", @"C:\Stuff\A", "*", 7, ["Best & brightest"]);
    private static readonly KeepRule B = new("B", @"C:\Stuff\B", "*Frames", 14, []);

    [Fact]
    public void Rules_can_be_added_changed_and_removed_without_losing_the_rest()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "settings.json");
        new Settings([@"C:\"], [A]).Save(file);

        Settings.Load(file).WithRule(null, B).Save(file);
        Settings.Load(file).WithRule("A", A with { Name = "A2", KeepDays = 30 }).Save(file);
        var saved = Settings.Load(file);
        Assert.Equal([@"C:\"], saved.Drives);
        Assert.Equal(["A2", "B"], saved.Rules.Select(r => r.Name));
        Assert.Equal(30, saved.Rules[0].KeepDays);
        Assert.Equal("Best & brightest", Assert.Single(saved.Rules[0].AlwaysKeep ?? []));
        Assert.Contains("Best & brightest", File.ReadAllText(file));

        saved.WithRule("A2", null).Save(file);
        Assert.Equal("B", Assert.Single(Settings.Load(file).Rules).Name);
        Assert.Equal([file], Directory.GetFiles(temp.Path));
    }
}

public class RuleEditorTests
{
    [Fact]
    public void Fills_in_an_existing_rule_and_gives_it_back_unchanged() => Sta.Run(() =>
    {
        var rule = new KeepRule("Frames", @"C:\Stuff\Builds", "*Frames", 7, ["Best", "Last"]);

        var made = new RuleEditor(rule, ["Other"]).Rule;

        Assert.Equal(rule with { AlwaysKeep = null }, made with { AlwaysKeep = null });
        Assert.Equal(rule.AlwaysKeep, made.AlwaysKeep);
    });

    [Fact]
    public void Names_a_new_rule_after_its_folder_until_you_name_it() => Sta.Run(() =>
    {
        var editor = new RuleEditor(null, ["Logs"]);
        Assert.NotNull(editor.Problem);

        editor.FolderBox.Text = "\"C:\\Stuff\\Recordings\\\"";
        Assert.Equal("Recordings", editor.Rule.Name);
        Assert.Null(editor.Problem);

        editor.NameBox.Text = "Mine";
        editor.FolderBox.Text = @"C:\Stuff\Logs";
        Assert.Equal("Mine", editor.Rule.Name);

        editor.NameBox.Text = "logs";
        Assert.NotNull(editor.Problem);
    });

    [Fact]
    public void Will_not_save_nonsense() => Sta.Run(() =>
    {
        var editor = new RuleEditor(new("", @"C:\Stuff", "*", 14), []);
        Assert.True(editor.SaveButton.IsEnabled);

        editor.DaysBox.Text = "soon";
        Assert.False(editor.SaveButton.IsEnabled);

        editor.DaysBox.Text = "3";
        editor.MatchBox.Text = "tmp*";
        Assert.True(editor.SaveButton.IsEnabled);
        Assert.Equal("tmp*", editor.Rule.Match);
        Assert.Equal(3, editor.Rule.KeepDays);
    });
}
