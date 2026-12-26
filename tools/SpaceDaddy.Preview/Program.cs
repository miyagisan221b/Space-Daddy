using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SpaceDaddy.App;
using SpaceDaddy.Core;
using SpaceDaddy.Preview;

// Draws the Explore screen to picture files, using a made-up drive. No window opens and none of your own folders are read.
if (args is not [var folder])
{
    Console.Error.WriteLine("Say where to put the pictures, for example: dotnet run --project tools/SpaceDaddy.Preview -- docs");
    return 1;
}
Directory.CreateDirectory(folder);

var problem = "It took too long.";
var thread = new Thread(() =>
{
    // A plain Application on purpose. Creating the app's own one runs its start-up code, which opens the real window.
    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.Dark };
    app.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/SpaceDaddy;component/Look.xaml") });
    app.Dispatcher.BeginInvoke(async () =>
    {
        try
        {
            await DrawAsync();
            problem = null;
        }
        catch (Exception e)
        {
            problem = e.ToString();
        }
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });
    Dispatcher.Run();
}) { IsBackground = true };
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join(TimeSpan.FromMinutes(1));
if (problem is null) return 0;
Console.Error.WriteLine(problem);
return 1;

async Task DrawAsync()
{
    var window = new MainWindow();
    var size = new Size(1420, 868);
    var content = (UIElement)window.Content;
    window.Content = null;
    var frame = new Border { Child = content, Background = window.Background };
    TextElement.SetFontSize(frame, window.FontSize);
    TextElement.SetFontFamily(frame, window.FontFamily);
    TextElement.SetForeground(frame, (Brush)Application.Current.FindResource("TextFillColorPrimaryBrush"));

    var map = (MapView)window.FindName("MapPage");
    map.IsLive = false;
    map.LookAtDrives = _ => MadeUpDrive.Looks;
    map.Use(MadeUpDrive.Check);
    Lay();
    await map.GoToAsync(@"C:\");
    // The sky is painted in the background.
    await Task.Delay(500);
    Save("star-chart");
    ((RadioButton)map.FindName("GalaxyChoice")).IsChecked = true;
    Save("galaxy");
    map.ShowAllDrives();
    Save("drives");
    map.LookAtDrives = _ => MadeUpDrive.LooksWithPcs;
    map.ShowChips();
    Save("pcs");
    MadeUpReadings.Fill(map);
    map.ShowSystem();
    Save("system");
    ((RadioButton)map.FindName("ListChoice")).IsChecked = true;
    Save("system-list");

    void Lay()
    {
        frame.Measure(size);
        frame.Arrange(new(size));
        frame.UpdateLayout();
    }

    void Save(string name)
    {
        // Lists fill in over a few passes.
        for (var i = 0; i < 3; i++)
        {
            Lay();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
        var picture = new RenderTargetBitmap((int)(1.5 * size.Width), (int)(1.5 * size.Height), 144, 144, PixelFormats.Pbgra32);
        picture.Render(frame);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = File.Create(Path.Combine(folder, $"{name}.png"));
        png.Save(file);
        Console.WriteLine(file.Name);
    }
}
