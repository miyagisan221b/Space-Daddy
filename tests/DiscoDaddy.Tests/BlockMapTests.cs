using System.Windows;
using DiscoDaddy.App;

namespace DiscoDaddy.Tests;

public class BlockMapTests
{
    [Fact]
    public void Draws_tiny_blocks_without_crashing()
    {
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            try
            {
                var map = new BlockMap();
                map.Show([.. new long[] { 1_000_000, 50_000, 900, 40, 1 }.Select((bytes, i) => new Thing($"thing {i}", bytes, 0, Palette.Block(i), null, null))]);
                foreach (var size in new[] { new Size(900, 600), new Size(40, 30), new Size(5, 5) })
                {
                    map.Measure(size);
                    map.Arrange(new Rect(size));
                }
            }
            catch (Exception e)
            {
                problem = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(problem);
    }
}
