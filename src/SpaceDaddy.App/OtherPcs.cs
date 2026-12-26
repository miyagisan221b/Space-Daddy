using System.Collections.Concurrent;
using System.IO;
using SpaceDaddy.Core;

namespace SpaceDaddy.App;

/// <summary>Remembers how drives on other PCs looked last time they answered, because asking takes too long to do while drawing.</summary>
public static class OtherPcs
{
    private static readonly ConcurrentDictionary<string, DriveLook> Looks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> Away = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How it looked last time. Null when it has never answered.</summary>
    public static DriveLook? Known(string root)
    {
        if (!Looks.TryGetValue(root, out var look))
        {
            if (Settings.Snapshots.Latest(root) is not { } last) return null;
            look = Looks.GetOrAdd(root, new DriveLook(root, "", last.TotalBytes, last.FreeBytes));
        }
        return look with { IsAway = Away.ContainsKey(OtherPc.NameOf(root)) };
    }

    /// <summary>The watched ones, and any found since the app opened.</summary>
    public static IEnumerable<DriveChoice> All(IReadOnlyCollection<string> watched) => watched.Where(OtherPc.Is).Union(Looks.Keys, StringComparer.OrdinalIgnoreCase)
        .Select(root => new DriveChoice(root, "", Known(root)?.Total ?? 0, watched.Contains(root, StringComparer.OrdinalIgnoreCase), !Away.ContainsKey(OtherPc.NameOf(root))));

    /// <summary>Asks a PC which drives it has.</summary>
    /// <exception cref="OtherPcException">It can't be reached.</exception>
    public static async Task<IReadOnlyList<DriveLook>> FindAsync(string pc, CancellationToken cancel = default)
    {
        try
        {
            var looks = (await OtherPc.DrivesAsync(pc, cancel)).Select(d => new DriveLook(d.Root, "", d.Total, d.Free)).ToList();
            foreach (var look in looks) Looks[look.Root] = look;
            Away.TryRemove(pc, out _);
            return looks;
        }
        catch (OtherPcException)
        {
            Away[pc] = 0;
            throw;
        }
    }

    /// <summary>Asks every PC these drives are on, all at once.</summary>
    /// <returns>What went wrong, apart from PCs that are just off.</returns>
    public static async Task<IReadOnlyList<Exception>> RefreshAsync(IEnumerable<string> roots)
    {
        var problems = await Task.WhenAll(roots.Where(OtherPc.Is).Select(OtherPc.NameOf).Distinct(StringComparer.OrdinalIgnoreCase).Select(async pc =>
        {
            try
            {
                await FindAsync(pc);
                return null;
            }
            catch (OtherPcException e)
            {
                return e.IsOff ? null : e;
            }
        }));
        return [.. problems.OfType<Exception>()];
    }

    public static async Task<Snapshot> CheckAsync(string root, IProgress<ScanProgress>? progress, CancellationToken cancel)
    {
        // When a drive isn't mounted its folder is still there, only empty. Reading that would look like everything had gone.
        var look = (await FindAsync(OtherPc.NameOf(root), cancel)).FirstOrDefault(d => d.Root.Equals(root, StringComparison.OrdinalIgnoreCase))
            ?? throw new OtherPcException($"{Words.Letter(root)} isn't there right now.");
        var tree = await OtherPc.ScanAsync(look.Root, progress, cancel);
        return await Task.Run(() => Snapshot.From(tree, look.Total, look.Free, DateTimeOffset.Now), cancel);
    }

    /// <summary>The names in your SSH settings, to save typing them.</summary>
    public static IReadOnlyList<string> Suggestions()
    {
        try
        {
            return NamesIn(File.ReadLines(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Plenty of people don't have one. They can still type a name.
            return [];
        }
    }

    internal static IReadOnlyList<string> NamesIn(IEnumerable<string> lines) =>
        [.. lines.Select(l => l.Split([' ', '\t', '='], StringSplitOptions.RemoveEmptyEntries)).Where(w => w.Length > 1 && w[0].Equals("Host", StringComparison.OrdinalIgnoreCase))
            .SelectMany(w => w.Skip(1).TakeWhile(n => !n.StartsWith('#'))).Where(OtherPc.IsName).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
}
