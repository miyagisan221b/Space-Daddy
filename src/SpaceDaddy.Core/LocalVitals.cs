using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace SpaceDaddy.Core;

/// <summary>Reads how hard this PC is working, from the same counters Task Manager uses. It needs no admin rights.</summary>
public sealed partial class LocalVitals : IDisposable
{
    private readonly Lock _lock = new();
    private readonly IReadOnlyDictionary<string, string> _names = GraphicsCards.Names();
    private readonly Counters _counters = new();
    private readonly nint _cpu;
    private readonly nint _gpu;

    public LocalVitals()
    {
        // Utility is what Task Manager shows. Some virtual PCs don't have it.
        _cpu = _counters.Add(@"\Processor Information(_Total)\% Processor Utility");
        if (_cpu == 0) _cpu = _counters.Add(@"\Processor(_Total)\% Processor Time");
        _gpu = _counters.Add(@"\GPU Engine(*)\Utilization Percentage");
        // These measure what happened between two looks, so this is the first.
        _counters.Collect();
    }

    /// <summary>How hard it has worked since the last time this was asked.</summary>
    public Vitals Read()
    {
        lock (_lock)
        {
            var hasCounted = _counters.Collect();
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            var hasMemory = GlobalMemoryStatusEx(ref memory);
            return new(DateTimeOffset.Now, hasCounted && _counters.One(_cpu) is { } cpu ? Math.Clamp(cpu, 0, 100) : null, hasCounted ? AddUp(_counters.All(_gpu), _names) : [],
                hasMemory ? (long)(memory.Total - memory.Free) : null, hasMemory ? (long)memory.Total : null);
        }
    }

    public void Dispose()
    {
        lock (_lock) _counters.Dispose();
    }

    /// <summary>
    /// Windows counts each part of a graphics card separately for each program.
    /// A card is as busy as its busiest part, which is how Task Manager sees it too.
    /// </summary>
    /// <param name="names">The real cards, by the number Windows gives them. When it's empty, every card counts.</param>
    internal static IReadOnlyList<GpuVitals> AddUp(IEnumerable<(string Name, double Percent)> engines, IReadOnlyDictionary<string, string> names) =>
        [.. engines.Select(e => (Match: Engine().Match(e.Name), e.Percent)).Where(e => e.Match.Success)
            .GroupBy(e => e.Match.Groups["card"].Value, StringComparer.OrdinalIgnoreCase)
            .Where(card => names.Count == 0 || names.ContainsKey(card.Key))
            .OrderBy(card => card.Key, StringComparer.OrdinalIgnoreCase)
            .Select((card, i) => new GpuVitals(names.GetValueOrDefault(card.Key) ?? $"GPU {i + 1}", Math.Clamp(card.GroupBy(e => e.Match.Groups["part"].Value).Max(part => part.Sum(e => e.Percent)), 0, 100)))];

    [GeneratedRegex(@"^pid_\d+_luid_(?<card>0x[0-9A-F]+_0x[0-9A-F]+)_(?<part>phys_\d+_eng_\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex Engine();

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong Total;
        public ulong Free;
        public ulong TotalPageFile;
        public ulong FreePageFile;
        public ulong TotalVirtual;
        public ulong FreeVirtual;
        public ulong FreeExtendedVirtual;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);
}

/// <summary>The graphics cards in this PC.</summary>
internal static unsafe partial class GraphicsCards
{
    private const uint IsSoftware = 2;
    // Where these sit in the lists of functions that DirectX hands out.
    private const int Release = 2;
    private const int GetDescription = 10;
    private const int NextCard = 12;

    /// <summary>Each card's name, by the number the counters use for it. Empty when DirectX can't say.</summary>
    public static IReadOnlyDictionary<string, string> Names()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var id = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(in id, out var factory) < 0) return names;
        nint card;
        Card about;
        for (uint i = 0; ((delegate* unmanaged<nint, uint, nint*, int>)Function(factory, NextCard))(factory, i, &card) >= 0; i++)
        {
            if (((delegate* unmanaged<nint, Card*, int>)Function(card, GetDescription))(card, &about) >= 0 && (about.Flags & IsSoftware) == 0)
                names[$"0x{about.High:X8}_0x{about.Low:X8}"] = new string(about.Name);
            _ = ((delegate* unmanaged<nint, uint>)Function(card, Release))(card);
        }
        _ = ((delegate* unmanaged<nint, uint>)Function(factory, Release))(factory);
        return names;
    }

    private static nint Function(nint thing, int at) => (*(nint**)thing)[at];

    [StructLayout(LayoutKind.Sequential)]
    private struct Card
    {
        public fixed char Name[128];
        public uint Vendor;
        public uint Device;
        public uint Subsystem;
        public uint Revision;
        public nuint OwnMemory;
        public nuint SystemMemory;
        public nuint SharedMemory;
        public uint Low;
        public int High;
        public uint Flags;
    }

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid id, out nint factory);
}
