using System.Runtime.InteropServices;

namespace SpaceDaddy.Core;

/// <summary>Windows' own performance counters. None of these need admin rights.</summary>
internal sealed partial class Counters : IDisposable
{
    private const uint AsDouble = 0x200;
    private const uint NoCapAt100 = 0x8000;
    private const uint MoreData = 0x800007D2;
    private const uint NewData = 1;

    private nint _query;

    public Counters() => _query = PdhOpenQuery(null, 0, out var query) == 0 ? query : 0;

    /// <summary>Starts counting something, by its English name whatever language Windows is in.</summary>
    /// <returns>0 when this PC doesn't have it.</returns>
    public nint Add(string path) => _query != 0 && PdhAddEnglishCounter(_query, path, 0, out var counter) == 0 ? counter : 0;

    /// <summary>Takes a look. Most counters measure what happened between two of these.</summary>
    public bool Collect() => _query != 0 && PdhCollectQueryData(_query) == 0;

    public double? One(nint counter) => _query != 0 && counter != 0 && PdhGetFormattedCounterValue(counter, AsDouble | NoCapAt100, 0, out var value) == 0 && value.Status <= NewData ? value.Number : null;

    /// <summary>Every one of a kind, like every program. Anything that only just started has no number yet, so it counts as 0.</summary>
    public IReadOnlyList<(string Name, double Number)> All(nint counter)
    {
        uint size = 0;
        if (_query == 0 || counter == 0 || PdhGetFormattedCounterArray(counter, AsDouble | NoCapAt100, ref size, out _, 0) != MoreData) return [];
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, AsDouble | NoCapAt100, ref size, out var count, buffer) != 0) return [];
            var all = new (string, double)[count];
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<NamedValue>(buffer + i * Marshal.SizeOf<NamedValue>());
                all[i] = (Marshal.PtrToStringUni(item.Name) ?? "", item.Value.Status <= NewData ? item.Value.Number : 0);
            }
            return all;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_query != 0) _ = PdhCloseQuery(_query);
        _query = 0;
    }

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
}
