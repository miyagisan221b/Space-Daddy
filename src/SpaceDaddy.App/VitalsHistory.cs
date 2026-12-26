using System.IO;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>
/// Where the history of CPU, GPU and memory is kept. The folder someone picks can be on a drive that isn't always there,
/// so anything that can't go there waits in the usual folder and moves over later.
/// </summary>
public sealed class VitalsHistory(string? chosen, string? usual = null)
{
    public static string UsualFolder { get; } = Path.Combine(Settings.Home, "metrics");

    private readonly VitalsStore _usual = new(usual ?? UsualFolder);
    private readonly VitalsStore _chosen = new(chosen ?? usual ?? UsualFolder);

    private bool HasChosen => !_chosen.Folder.Equals(_usual.Folder, StringComparison.OrdinalIgnoreCase);

    public string Folder => _chosen.Folder;

    /// <summary>False when the chosen folder can't be reached right now.</summary>
    public bool IsThere => !HasChosen || Path.GetPathRoot(_chosen.Folder) is { Length: > 0 } root && Directory.Exists(root);

    public void Add(string pc, IReadOnlyCollection<Stretch> minutes)
    {
        if (HasChosen)
        {
            try
            {
                if (_usual.Pcs().Count > 0) _usual.MoveTo(_chosen);
                _chosen.Add(pc, minutes);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Unplugged, or a network folder that's away.
            }
        }
        _usual.Add(pc, minutes);
    }

    public IReadOnlyList<Stretch> Read(string pc, DateTime from, DateTime to, bool hours) => Join(s => hours ? s.ReadHours(pc, from, to) : s.ReadMinutes(pc, from, to));

    public DateTime? Newest(string pc) => Try(_chosen, s => s.Newest(pc)) is { } there ? there : Try(_usual, s => s.Newest(pc));

    public long TotalBytes() => Try(_chosen, s => s.TotalBytes()) + (HasChosen ? Try(_usual, s => s.TotalBytes()) : 0);

    public (int Days, int Months) TooOld(KeepVitals keep) => Try(_chosen, s => s.TooOld(keep, DateTime.UtcNow));

    public void Tidy(KeepVitals keep)
    {
        foreach (var store in HasChosen ? new[] { _usual, _chosen } : [_usual])
            Try(store, s =>
            {
                s.Tidy(keep, DateTime.UtcNow);
                return true;
            });
    }

    /// <summary>Takes everything along to a new folder.</summary>
    /// <exception cref="IOException">It couldn't all be moved. What's left is still where it was.</exception>
    public void MoveTo(string? folder)
    {
        var next = new VitalsStore(folder ?? _usual.Folder);
        _chosen.MoveTo(next);
        if (HasChosen) _usual.MoveTo(next);
    }

    private IReadOnlyList<Stretch> Join(Func<VitalsStore, IReadOnlyList<Stretch>> read)
    {
        var there = Try(_chosen, read) ?? [];
        var waiting = HasChosen ? Try(_usual, read) ?? [] : [];
        return waiting.Count == 0 ? there : [.. there.ExceptBy(waiting.Select(w => w.Start), t => t.Start).Concat(waiting).OrderBy(s => s.Start)];
    }

    private static T? Try<T>(VitalsStore store, Func<VitalsStore, T> look)
    {
        try
        {
            return look(store);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Pulled out while we were looking.
            return default;
        }
    }
}
