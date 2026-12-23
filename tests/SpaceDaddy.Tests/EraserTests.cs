using System.IO;
using SpaceDaddy.App;
using SpaceDaddy.Core;

namespace SpaceDaddy.Tests;

public class EraserTests
{
    private sealed class Heard : IProgress<long>
    {
        public long Last { get; private set; }

        public void Report(long value) => Last = value;
    }

    [Fact]
    public void Deletes_folders_and_files_even_read_only_ones()
    {
        using var temp = new TempFolder();
        temp.File(@"old\deep\a.bin", 300);
        temp.File("b.bin", 20);
        temp.File("keep.bin", 5);
        var folder = Path.Combine(temp.Path, "old");
        var file = Path.Combine(temp.Path, "b.bin");
        File.SetAttributes(Path.Combine(folder, "deep", "a.bin"), FileAttributes.ReadOnly);
        var heard = new Heard();

        Assert.Equal(new Erased(0, false), Eraser.Erase([folder, file], heard));

        Assert.False(RecycleBin.Exists(folder) || RecycleBin.Exists(file));
        Assert.True(File.Exists(Path.Combine(temp.Path, "keep.bin")));
        Assert.Equal(320, heard.Last);
    }

    [Fact]
    public void Leaves_what_is_in_use_and_says_so()
    {
        using var temp = new TempFolder();
        temp.File(@"old\used.bin", 10);
        temp.File(@"old\free.bin", 10);
        var folder = Path.Combine(temp.Path, "old");
        using var inUse = File.Open(Path.Combine(folder, "used.bin"), FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Equal(1, Eraser.Erase([folder]).Left);

        Assert.True(File.Exists(Path.Combine(folder, "used.bin")));
        Assert.False(File.Exists(Path.Combine(folder, "free.bin")));
    }

    [Fact]
    public void Stops_when_asked()
    {
        using var temp = new TempFolder();
        temp.File(@"old\a.bin", 10);
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.True(Eraser.Erase([Path.Combine(temp.Path, "old")], null, stop.Token).WasStopped);
        Assert.True(File.Exists(Path.Combine(temp.Path, "old", "a.bin")));
    }

    // The path is made up on purpose: if the check ever breaks, this test still has nothing to delete.
    [Fact]
    public void Refuses_anything_Windows_needs()
    {
        var madeUp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "space-daddy-" + Guid.NewGuid().ToString("N"));
        Assert.False(RecycleBin.Exists(madeUp));
        Assert.Throws<ArgumentException>(() => Eraser.Erase([madeUp]));
    }
}
