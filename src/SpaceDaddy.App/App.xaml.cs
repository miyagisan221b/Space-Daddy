using System.Windows;
using System.Windows.Threading;

namespace SpaceDaddy.App;

public partial class App : Application
{
    private readonly ProblemCounter _problems = new(5, TimeSpan.FromSeconds(10));
    private Doorbell? _bell;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        TaskScheduler.UnobservedTaskException += (_, problem) => Trouble.Write(problem.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, problem) => Trouble.Write((Exception)problem.ExceptionObject);
        if (e.Args.Contains(Recorder.StopArgument))
        {
            Recorder.Stop();
            Shutdown();
            return;
        }
        if (!e.Args.Contains(NightWatch.Argument) && !e.Args.Contains(Recorder.Argument))
        {
            DispatcherUnhandledException += OnProblem;
            var wantsOverview = NightWatch.IsFromNotification(e.Args);
            _bell = Doorbell.Answer(Settings.Home, wantsOverview, overview => Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.ComeForward(overview)));
            if (_bell is null)
            {
                Shutdown();
                return;
            }
            // Building the window takes a while, so the slow jobs that don't need it start first and run alongside.
            _ = Task.Run(() => Nebula.Sky);
            MapView.ReadEarly();
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            if (wantsOverview) window.ComeForward(true);
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var exitCode = 0;
        try
        {
            if (e.Args.Contains(Recorder.Argument)) await Recorder.RunAsync();
            else await NightWatch.RunAsync();
        }
        catch (Exception problem)
        {
            // Nobody is watching, so leave a note where the next look will find it.
            Trouble.Write(problem);
            exitCode = 1;
        }
        Shutdown(exitCode);
    }

    private void OnProblem(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Trouble.Write(e.Exception);
        e.Handled = true;
        if (MainWindow is MainWindow { IsLoaded: true } window && !_problems.IsTooMany(DateTime.Now))
        {
            window.SayProblem(e.Exception);
            return;
        }
        // Either there's no window to say it in, or it keeps happening.
        DispatcherUnhandledException -= OnProblem;
        MessageBox.Show($"Space Daddy ran into a problem and has to close.\n\nThe details are in {Trouble.File}", "Space Daddy");
        Shutdown(1);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _bell?.Dispose();
        base.OnExit(e);
    }
}
