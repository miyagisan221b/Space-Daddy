using System.Globalization;
using System.Text.RegularExpressions;

namespace SpaceDaddy.Core;

/// <summary>What one program is using, with all its processes added up.</summary>
/// <param name="Cpu">0 to 100, as a share of the whole PC.</param>
public sealed record ProgramUse(string Name, int Count, double Cpu, long Memory);

/// <summary>What's running on a PC, and what it's using. Only names are read: a whole command line can have a password in it.</summary>
public static partial class Programs
{
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestLook = TimeSpan.FromSeconds(20);

    // One look, a second's wait and another look. The app works out the rest, because every version of top answers differently.
    private const string TwoLooks = """
        LC_ALL=C; export LC_ALL
        echo SPACE
        getconf PAGESIZE
        look() { read -r line </proc/stat; echo "$line"; cat /proc/[0-9]*/stat 2>/dev/null; echo END; }
        look; sleep 1; look
        """;

    /// <param name="pc">Empty for this PC.</param>
    /// <exception cref="OtherPcException">It can't be reached.</exception>
    public static async Task<IReadOnlyList<ProgramUse>> LookAsync(string pc, CancellationToken cancel = default)
    {
        if (pc.Length == 0) return await LookHereAsync(cancel).ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(LongestLook);
        try
        {
            var said = await Ssh.AskAsync(pc, OtherPc.InPlainShell(TwoLooks), (answer, stop) => new StreamReader(answer).ReadToEndAsync(stop), limit.Token).ConfigureAwait(false);
            return Read(said) ?? throw OtherPcException.NotLinux(pc);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw OtherPcException.NoAnswer(pc);
        }
    }

    private static async Task<IReadOnlyList<ProgramUse>> LookHereAsync(CancellationToken cancel)
    {
        using var counters = new Counters();
        var cpu = counters.Add(@"\Process(*)\% Processor Time");
        // What Task Manager shows as a program's memory.
        var memory = counters.Add(@"\Process(*)\Working Set - Private");
        counters.Collect();
        await Task.Delay(Between, cancel).ConfigureAwait(false);
        counters.Collect();
        var all = counters.All(cpu).Select(c => (c.Name, Cpu: c.Number / Environment.ProcessorCount, Memory: 0L, Count: 0))
            .Concat(counters.All(memory).Select(m => (m.Name, Cpu: 0d, Memory: (long)m.Number, Count: 1)));
        return AddUp(all.Where(p => p.Name is not ("_Total" or "Idle")).Select(p => (Copy().Replace(p.Name, ""), p.Cpu, p.Memory, p.Count)));
    }

    /// <summary>Null when it isn't what a Linux PC says.</summary>
    internal static IReadOnlyList<ProgramUse>? Read(string said)
    {
        var lines = said.Split('\n').Select(l => l.TrimEnd('\r')).SkipWhile(l => l != "SPACE").Skip(1).ToList();
        if (lines.Count < 3 || !long.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out var page)) return null;
        var end = lines.IndexOf("END");
        if (end < 0 || lines.IndexOf("END", end + 1) is not (> 0 and var last)) return null;
        var (before, after) = (ReadLook(lines[1..end]), ReadLook(lines[(end + 1)..last]));
        var passed = after.All - before.All;
        if (passed <= 0) return null;
        return AddUp(after.Each.Values.Select(p =>
        {
            // The number may have been handed on to a new program in between.
            var was = before.Each.TryGetValue(p.Id, out var old) && old.Started == p.Started ? old.Ticks : 0;
            return (p.Name, Cpu: 100.0 * Math.Max(0, p.Ticks - was) / passed, p.Pages * page, 1);
        }));
    }

    private sealed record Process(long Id, string Name, long Ticks, long Started, long Pages);

    private static (long All, Dictionary<long, Process> Each) ReadLook(IReadOnlyList<string> lines)
    {
        var all = lines.Count == 0 ? 0 : lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Sum(n => long.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) ? ticks : 0);
        return (all, lines.Skip(1).Select(ReadProcess).OfType<Process>().DistinctBy(p => p.Id).ToDictionary(p => p.Id));
    }

    // "123 (some name) S 1 ..." where the name can have anything in it, even brackets.
    private static Process? ReadProcess(string line)
    {
        var (open, close) = (line.IndexOf('('), line.LastIndexOf(')'));
        if (open < 1 || close < open) return null;
        var rest = line[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return rest.Length > 21 && Number(line[..open].Trim()) is { } id && Number(rest[11]) is { } user && Number(rest[12]) is { } system && Number(rest[19]) is { } started && Number(rest[21]) is { } pages
            ? new(id, line[(open + 1)..close], user + system, started, pages) : null;

        static long? Number(string text) => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static IReadOnlyList<ProgramUse> AddUp(IEnumerable<(string Name, double Cpu, long Memory, int Count)> processes) =>
        [.. processes.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g => new ProgramUse(g.Key, g.Sum(p => p.Count), Math.Clamp(g.Sum(p => p.Cpu), 0, 100), g.Sum(p => p.Memory)))
            .OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Memory)];

    // Windows numbers programs that are open more than once: "chrome#2".
    [GeneratedRegex(@"#\d+$")]
    private static partial Regex Copy();
}
