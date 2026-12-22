using System.Runtime.InteropServices;

namespace SpaceDaddy.App;

/// <summary>Keeps to one window. Opening the app again, or clicking its notification, brings up the one that's already there.</summary>
public sealed partial class Doorbell : IDisposable
{
    private const int AnyProgram = -1;

    private readonly EventWaitHandle _open;
    private readonly EventWaitHandle _overview;
    private readonly List<RegisteredWaitHandle> _waits = [];

    private Doorbell(EventWaitHandle open, EventWaitHandle overview) => (_open, _overview) = (open, overview);

    /// <summary>Rings if the app is already open and returns null. Otherwise this is the first, and hears later rings.</summary>
    /// <param name="wantsOverview">Ask for Overview, not just the window.</param>
    /// <param name="rung">Called on a background thread. True when Overview is wanted.</param>
    public static Doorbell? Answer(string home, bool wantsOverview, Action<bool> rung)
    {
        // Names can't have a backslash. Using the settings folder keeps a test copy apart from the real one.
        var name = $@"Local\SpaceDaddy {home.Replace('\\', '/').ToUpperInvariant()}";
        var open = new EventWaitHandle(false, EventResetMode.AutoReset, name + " open", out var isFirst);
        var overview = new EventWaitHandle(false, EventResetMode.AutoReset, name + " overview");
        var bell = new Doorbell(open, overview);
        if (isFirst)
        {
            bell._waits.Add(ThreadPool.RegisterWaitForSingleObject(open, (_, _) => rung(false), null, Timeout.Infinite, false));
            bell._waits.Add(ThreadPool.RegisterWaitForSingleObject(overview, (_, _) => rung(true), null, Timeout.Infinite, false));
            return bell;
        }
        // Windows only lets the program you just used come to the front, so pass that on.
        _ = AllowSetForegroundWindow(AnyProgram);
        (wantsOverview ? overview : open).Set();
        bell.Dispose();
        return null;
    }

    public void Dispose()
    {
        foreach (var wait in _waits) wait.Unregister(null);
        _open.Dispose();
        _overview.Dispose();
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);
}
