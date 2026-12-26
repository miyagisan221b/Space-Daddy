using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace SpaceDaddy.Core;

/// <summary>Reads how hard this PC is working, from the same counters Task Manager uses. It needs no admin rights.</summary>
public sealed partial class LocalVitals : IDisposable
{
    private const uint AsDouble = 0x200;
    private const uint NoCapAt100 = 0x8000;
    private const uint MoreData = 0x800007D2;
    private const uint NewData = 1;

    private readonly Lock _lock = new();
    private readonly IReadOnlyDictionary<string, string> _names = GraphicsCards.Names();
    private nint _query;
    private readonly nint _cpu;
    private readonly nint _gpu;

    public LocalVitals()
    {
        if (PdhOpenQuery(null, 0, out _query) != 0)
        {
            _query = 0;
            return;
        }
        // Utility is what Task Manager shows. Some virtual PCs don't have it.
        if (PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Utility", 0, out _cpu) != 0 && PdhAddEnglishCounter(_query, @"\Processor(_Total)\% Processor Time", 0, out _cpu) != 0) _cpu = 0;
        if (PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _gpu) != 0) _gpu = 0;
        // These measure what happened between two looks, so this is the first.
        _ = PdhCollectQueryData(_query);
    }

    /// <summary>How hard it has worked since the last time this was asked.</summary>
    public Vitals Read()
    {
        lock (_lock)
        {
            var collected = _query != 0 && PdhCollectQueryData(_query) == 0;
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            var hasMemory = GlobalMemoryStatusEx(ref memory);
            return new(DateTimeOffset.Now, collected ? ReadCpu() : null, collected ? ReadGpus() : [],
                hasMemory ? (long)(memory.Total - memory.Free) : null, hasMemory ? (long)memory.Total : null);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_query != 0) _ = PdhCloseQuery(_query);
            _query = 0;
        }
    }

    private double? ReadCpu() => _cpu != 0 && PdhGetFormattedCounterValue(_cpu, AsDouble | NoCapAt100, 0, out var value) == 0 && value.Status <= NewData ? Math.Clamp(value.Number, 0, 100) : null;

    private IReadOnlyList<GpuVitals> ReadGpus()
    {
        if (_gpu == 0) return [];
        uint size = 0;
        if (PdhGetFormattedCounterArray(_gpu, AsDouble | NoCapAt100, ref size, out _, 0) != MoreData) return [];
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_gpu, AsDouble | NoCapAt100, ref size, out var count, buffer) != 0) return [];
            var engines = new List<(string, double)>((int)count);
            var each = Marshal.SizeOf<NamedValue>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<NamedValue>(buffer + i * each);
                engines.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value.Status <= NewData ? item.Value.Number : 0));
            }
            return AddUp(engines, _names);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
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
    private struct CounterValue
    {
        public uint Status;
        public double Number;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NamedValue
    {
        public nint Name;
        public CounterValue Value;
    }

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

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQuery(string? source, nint user, out nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out CounterValue value);

    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static partial uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, nint items);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCloseQuery(nint query);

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
