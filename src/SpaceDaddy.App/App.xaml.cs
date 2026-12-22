using System.IO;
using System.Windows;

namespace SpaceDaddy.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!e.Args.Contains(NightWatch.Argument))
        {
            // Building the window takes a while, so the slow jobs that don't need it start first and run alongside.
            _ = Task.Run(() => Nebula.Sky);
            MapView.ReadEarly();
            MainWindow = new MainWindow();
            MainWindow.Show();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var exitCode = 0;
        try
        {
            await NightWatch.RunAsync();
        }
        catch (Exception problem)
        {
            // Nobody is watching at 3:45 am, so leave a note where the next look will find it.
            File.AppendAllText(Path.Combine(Settings.Home, "night-watch-errors.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm} {problem}{Environment.NewLine}");
            exitCode = 1;
        }
        Shutdown(exitCode);
    }
}
