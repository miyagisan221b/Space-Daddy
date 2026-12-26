using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace SpaceDaddy.Tests;

/// <summary>
/// Runs a test on the one thread that every test with Windows controls shares. The app only ever draws on one thread, and its caches count on that:
/// giving each test its own made the tests hang now and then.
/// </summary>
public static class Sta
{
    private static readonly Lazy<Dispatcher> Screen = new(Start);

    public static void Run(Action test)
    {
        ExceptionDispatchInfo? problem = null;
        Screen.Value.Invoke(() =>
        {
            // Otherwise a test that waits for something slow would wait for this thread, which is busy waiting.
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                test();
            }
            catch (Exception e)
            {
                problem = ExceptionDispatchInfo.Capture(e);
            }
        });
        problem?.Throw();
    }

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                // A plain one on purpose. The app's own would open its window.
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.Dark };
                app.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/SpaceDaddy;component/Look.xaml") });
                ready.SetResult(Dispatcher.CurrentDispatcher);
            }
            catch (Exception e)
            {
                ready.SetException(e);
                return;
            }
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }
}
