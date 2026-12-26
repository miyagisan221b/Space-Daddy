using System.Text;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class OtherPcTests
{
    private const string Root = @"\\attic-pc\:data";
    private const long MB = 1024 * 1024;

    private static string Blocks(long megabytes) => $"{megabytes * MB / 512}";

    private static Task<FolderNode> Read(string list) => OtherPc.ReadListAsync(Root, new Trickle(Encoding.UTF8.GetBytes(list.Replace('|', '\0'))), null, default);

    [Theory]
    [InlineData("/", @"\\attic-pc\:")]
    [InlineData("/data", @"\\attic-pc\:data")]
    [InlineData("/mnt/big disk", @"\\attic-pc\:mnt:big disk")]
    public void Drives_can_be_written_as_paths_and_back(string folder, string root)
    {
        Assert.Equal(root, OtherPc.RootFor("attic-pc", folder));
        Assert.True(OtherPc.Is(root));
        Assert.Equal(("attic-pc", folder), (OtherPc.NameOf(root), OtherPc.PathThere(root)));
        Assert.Equal(root, Path.GetPathRoot(Path.Join(root, "films", "a:b.mkv")));
        Assert.Equal(root, Path.GetDirectoryName(Path.Join(root, "films")));
        Assert.Null(Path.GetDirectoryName(root));
        Assert.Equal($"{folder.TrimEnd('/')}/films/a:b.mkv", OtherPc.PathThere(Path.Join(root, "films", "a:b.mkv")));
        Assert.Equal(root, Drives.Tidied(root));
    }

    [Theory]
    [InlineData(@"C:\Stuff")]
    [InlineData(@"\\nas\films")]
    [InlineData(@"\\nas")]
    [InlineData(@"\\?\C:\Stuff")]
    [InlineData("")]
    [InlineData(null)]
    public void Everything_else_is_left_as_it_was(string? path) => Assert.False(OtherPc.Is(path));

    // These end up on a command line, so a name must never be able to turn into an option or a second command.
    [Theory]
    [InlineData("-oProxyCommand=calc")]
    [InlineData("sam@-x")]
    [InlineData("attic pc")]
    [InlineData("attic;ls")]
    [InlineData("attic-pc\n")]
    [InlineData("")]
    public async Task Refuses_names_that_could_be_something_else(string pc)
    {
        Assert.False(OtherPc.IsName(pc));
        Assert.Null(OtherPc.RootFor(pc, "/data"));
        Assert.Null(Drives.Tidied($@"\\{pc}\:data"));
        await Assert.ThrowsAsync<OtherPcException>(() => OtherPc.DrivesAsync(pc));
    }

    [Fact]
    public void Finds_the_real_drives()
    {
        var drives = OtherPc.ReadDrives("attic-pc", "Welcome to attic-pc!\n   1B-blocks         Used        Avail Mounted on\n316464824320 109201088512 193267052544 /\n  2040373248    195289088   1720934400 /boot\n 1124999168  6606848 1118392320 /boot/efi\n1000 600 300 /mnt/big disk\n0 0 0 /odd\n");

        Assert.Equal([@"\\attic-pc\:", @"\\attic-pc\:mnt:big disk"], drives.Select(d => d.Root));
        Assert.Equal((900, 300), (drives[1].Total, drives[1].Free));
    }

    [Fact]
    public async Task Builds_the_folders_from_the_list()
    {
        var tree = await Read($"Hello from .bashrc\nSPACE|D0/data|F1/{Blocks(1)}/a.txt|D1/films|F2/{Blocks(30)}/été.mkv|D2/old|F3/{Blocks(50)}/b.mkv|F2/{Blocks(2)}/c.mkv|D1/empty|F1/{Blocks(25)}/last\nline.zip|E|");

        Assert.Equal(108 * MB, tree.TotalBytes);
        Assert.Equal(5, tree.FileCount);
        Assert.Equal(["films", "empty"], tree.Children.Select(c => c.Name));
        Assert.Equal(82 * MB, tree.Children[0].TotalBytes);
        Assert.Equal("été.mkv", Assert.Single(tree.Children[0].BigFiles).Name);
        Assert.Equal(@"\\attic-pc\:data\films\old", tree.Children[0].Children[0].Path);
        Assert.Equal("last\nline.zip", Assert.Single(tree.BigFiles).Name);
        Assert.Equal(82 * MB, tree.Kinds!["Video"]);
    }

    // Backups are often made of these. Counted every time, they'd add up to more than the drive holds.
    [Fact]
    public async Task A_file_with_several_names_counts_once()
    {
        var tree = await Read($"SPACE|D0/data|D1/mon|H2/{Blocks(40)}/77/a.iso|D1/tue|H2/{Blocks(40)}/77/a.iso|H2/{Blocks(40)}/78/b.iso|E|");
        Assert.Equal(80 * MB, tree.TotalBytes);
        Assert.Equal(80 * MB, tree.Kinds!["Disk images"]);
    }

    // Half a list would look like most of the drive had been cleared.
    [Theory]
    [InlineData("SPACE|D0/data|D1/films|F2/8/a.mk")]
    [InlineData("SPACE|D0/data|")]
    [InlineData("SPACE|E|")]
    [InlineData("")]
    [InlineData("SPACE|D0/data|Fx/8/a|E|")]
    public async Task Never_takes_half_a_list_for_a_whole_one(string list) => await Assert.ThrowsAsync<OtherPcException>(() => Read(list));

    [Fact]
    public async Task Odd_names_stay_in_their_folder()
    {
        var tree = await Read($@"SPACE|D0/data|D1/a\b|F2/{Blocks(30)}/c\d.zip|E|");
        var folder = Assert.Single(tree.Children);
        Assert.Equal(Root, Path.GetDirectoryName(folder.Path));
        Assert.Equal(@"/data/a\b/c\d.zip", OtherPc.PathThere(Path.Join(folder.Path, folder.BigFiles[0].Name)));
    }

    [Fact]
    public async Task Saves_and_opens_again_with_nothing_missing()
    {
        using var temp = new TempFolder();
        var store = new SnapshotStore(temp.Path);
        var tree = await Read($"SPACE|D0/data|D1/Film|F2/{Blocks(30)}/a.mkv|D1/film|F2/{Blocks(50)}/A.mkv|E|");
        store.Save(Snapshot.From(tree, 900 * MB, 300 * MB, DateTimeOffset.Now));
        store.Save(new(@"\\attic-pc\:", DateTimeOffset.Now, 5, 4, new() { [@"\\attic-pc\:"] = 1 }));

        var again = store.Newest(Root)!.ToTree();
        Assert.Equal(80 * MB, Assert.Single(again.Children).TotalBytes);
        Assert.Equal(80 * MB, Assert.Single(again.Children[0].BigFiles).Bytes);
        Assert.Equal((900 * MB, 300 * MB), (store.Latest(Root)!.TotalBytes, store.Latest(Root)!.FreeBytes));
        Assert.Equal(5, store.Latest(@"\\attic-pc\:")!.TotalBytes);
        Assert.Null(store.Latest(@"\\shed-pc\:"));
    }

    [Fact]
    public void Nothing_there_can_be_removed()
    {
        foreach (var path in new[] { Root, Root + @"\films", Root + @"\films\a.mkv" })
        {
            Assert.True(Protected.Covers(path));
            Assert.Throws<ArgumentException>(() => Eraser.Erase([path]));
            Assert.NotNull(new KeepRule("Old films", path, "*.mkv", 7).Problem());
        }
        Assert.False(Protected.Covers(@"\\nas\films\old"));
    }

    [Fact]
    public void Says_what_grew_without_the_pc_getting_in_the_way() => Assert.Equal("films › old", FolderLabel.For(Root + @"\films\old"));

    [Fact]
    public void Says_what_went_wrong_in_plain_words()
    {
        Assert.Contains("SSH key", Ssh.Explain("attic-pc", "sam@attic-pc: Permission denied (publickey).").Message);
        Assert.Contains("hasn't met", Ssh.Explain("attic-pc", "Host key verification failed.").Message);
        Assert.False(Ssh.Explain("attic-pc", "Host key verification failed.").IsOff);
        Assert.True(Ssh.Explain("attic-pc", "ssh: connect to host attic-pc port 22: Connection timed out").IsOff);
        Assert.Equal("attic-pc isn't answering. It may be off or asleep.", Trouble.Describe(OtherPcException.NoAnswer("attic-pc")));
    }

    [Fact]
    public void Names_drives_and_places_the_way_people_would()
    {
        Assert.Equal(["C:", "attic-pc", "attic-pc /data"], new[] { @"C:\", @"\\attic-pc\:", Root }.Select(Words.Letter));
        Assert.Equal("/data/films on attic-pc", Words.Place(Root + @"\films"));
        Assert.Equal(@"C:\Films", Words.Place(@"C:\Films"));
        Assert.All(new[] { "/data", "/mnt/films", "/home", "/srv" }, folder => Assert.NotEqual(Palette.HueOf(@"\\attic-pc\:"), Palette.HueOf(OtherPc.RootFor("attic-pc", folder)!)));
        Assert.True(Math.Abs(Palette.HueOf(Root) - Palette.Gold) > 10);
    }

    [Fact]
    public void Suggests_names_from_your_ssh_settings() =>
        Assert.Equal(["attic-pc", "shed-pc"], OtherPcs.NamesIn(["Host shed-pc *.lan !old", "  HostName 10.0.0.9", "# Host nope", "host=attic-pc # upstairs", "Host *"]));

    [Fact]
    public void Settings_keep_drives_on_other_pcs()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "settings.json");
        new Settings([@"C:\"], []).WithDrive(Root, true).Save(file);
        Assert.Equal([@"C:\", Root], Settings.Load(file).Drives);
    }

    [Fact]
    public void Asks_for_drives_and_says_how_it_went() => Sta.Run(() =>
    {
        var page = new SettingsPage { Find = pc => pc == "attic-pc" ? Task.FromResult<IReadOnlyList<DriveLook>>([new(Root, "", 9, 3)]) : throw OtherPcException.NoAnswer(pc) };
        var found = 0;
        page.DrivesFound += () => found++;

        page.PcBox.Text = "-oops";
        page.FindAsync().GetAwaiter().GetResult();
        Assert.StartsWith("Type the PC's name", page.PcNote.Text);
        page.PcBox.Text = "shed-pc";
        page.FindAsync().GetAwaiter().GetResult();
        Assert.Contains("isn't answering", page.PcNote.Text);
        Assert.Equal(0, found);

        page.PcBox.Text = " attic-pc ";
        page.FindAsync().GetAwaiter().GetResult();
        Assert.StartsWith("Found 1 drive on attic-pc", page.PcNote.Text);
        Assert.Equal(1, found);
        Assert.True(page.FindButton.IsEnabled);
    });

    /// <summary>Hands over a few bytes at a time, the way a network does.</summary>
    private sealed class Trickle(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) => base.ReadAsync(buffer[..Math.Min(7, buffer.Length)], cancel);
    }
}
