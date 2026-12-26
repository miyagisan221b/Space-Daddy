using System.Windows.Threading;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Reads every PC while someone is looking at the System view, and stops when they look away.</summary>
public sealed class LiveVitals
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(2);
    // A PC that's off is asked less and less often.
    private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1)];

    private readonly Dictionary<string, CancellationTokenSource> _running = [];
    private readonly Dispatcher _screen = Dispatcher.CurrentDispatcher;
    private HashSet<string> _on = [];
    private bool _isRunning;

    public LiveVitals()
    {
        Watch = (name, seen, cancel) => name.Length == 0 ? WatchThisPcAsync(seen, cancel) : OtherVitals.WatchAsync(name, seen, cancel);
        Post = action => _screen.BeginInvoke(action);
    }

    /// <summary>Hands over readings from one PC until it's cancelled or fails. The name is empty for this PC.</summary>
    public Func<string, Action<Vitals>, CancellationToken, Task> Watch { get; set; }

    /// <summary>Gets something done on the thread that draws.</summary>
    public Action<Action> Post { get; set; }

    public Func<TimeSpan, CancellationToken, Task> Wait { get; set; } = Task.Delay;

    /// <summary>When a PC was last heard from, for one that hasn't answered since the app opened.</summary>
    public Func<string, DateTimeOffset?> LastHeard { get; set; } = _ => null;

    /// <summary>This PC first.</summary>
    public IReadOnlyList<PcVitals> Pcs { get; private set; } = [];

    /// <summary>There are other PCs than before.</summary>
    public event Action? PcsChanged;

    /// <summary>It started reading, or stopped.</summary>
    public event Action<bool>? Running;

    /// <summary>One PC has something new to show.</summary>
    public event Action<PcVitals>? Changed;

    /// <param name="pcs">Each PC, the name SSH knows it by, and how many drives it has.</param>
    /// <param name="on">The other PCs whose readings are wanted. This one always is.</param>
    public void Use(IReadOnlyList<(string Pc, string SshName, int Drives)> pcs, IEnumerable<string> on)
    {
        _on = [Pc.This, .. on.Select(p => p.ToLowerInvariant())];
        var before = Pcs;
        Pcs = [.. pcs.Select(p => before.FirstOrDefault(b => b.Pc == p.Pc) ?? new PcVitals(p.Pc) { SshName = p.SshName, LastSeen = LastHeard(p.Pc) })];
        foreach (var (pc, look) in Pcs.Zip(pcs)) pc.DriveCount = look.Drives;
        if (!Pcs.SequenceEqual(before)) PcsChanged?.Invoke();
        Match();
    }

    /// <summary>Starts or stops reading.</summary>
    public void Run(bool on)
    {
        if (_isRunning == on) return;
        _isRunning = on;
        Match();
        Running?.Invoke(on);
    }

    /// <summary>Asks again now, without waiting for the next try.</summary>
    public void TryAgain(PcVitals pc)
    {
        Stop(pc.Pc);
        Match();
    }

    private void Match()
    {
        var wanted = _isRunning ? Pcs.Where(p => _on.Contains(p.Pc)).ToList() : [];
        foreach (var gone in _running.Keys.Except(wanted.Select(p => p.Pc)).ToList()) Stop(gone);
        foreach (var pc in Pcs)
        {
            if (!_on.Contains(pc.Pc))
            {
                if (!pc.IsOff) Tell(pc, () => pc.Become(PcState.Off));
                continue;
            }
            if (!_isRunning || _running.ContainsKey(pc.Pc)) continue;
            var stop = _running[pc.Pc] = new();
            Tell(pc, () => pc.Become(PcState.Asking));
            KeepReadingAsync(pc, stop.Token).Go();
        }
    }

    private void Stop(string pc)
    {
        if (!_running.Remove(pc, out var stop)) return;
        stop.Cancel();
        stop.Dispose();
    }

    private async Task KeepReadingAsync(PcVitals pc, CancellationToken cancel)
    {
        for (var failures = 0; !cancel.IsCancellationRequested; failures++)
        {
            var hasAnswered = false;
            OtherPcException? problem = null;
            try
            {
                await Watch(pc.SshName, reading =>
                {
                    hasAnswered = true;
                    Say(() => pc.Take(reading));
                }, cancel);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (OtherPcException e)
            {
                problem = e;
            }
            if (hasAnswered) failures = 0;
            Say(() => pc.Become(problem is { IsOff: false } ? PcState.Trouble : hasAnswered ? PcState.Lost : PcState.Away, problem?.Message ?? ""));
            try
            {
                await Wait(Waits[Math.Min(failures, Waits.Length - 1)], cancel);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        // Something may still be on its way after it has been stopped.
        void Say(Action change) => Post(() =>
        {
            if (!cancel.IsCancellationRequested) Tell(pc, change);
        });
    }

    private void Tell(PcVitals pc, Action change)
    {
        change();
        Changed?.Invoke(pc);
    }

    private static async Task WatchThisPcAsync(Action<Vitals> seen, CancellationToken cancel)
    {
        using var local = await Task.Run(() => new LocalVitals(), cancel).ConfigureAwait(false);
        for (var wait = First; ; wait = Between)
        {
            await Task.Delay(wait, cancel).ConfigureAwait(false);
            seen(local.Read());
        }
    }
}
