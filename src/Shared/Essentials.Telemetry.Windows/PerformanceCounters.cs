using System.Runtime.InteropServices;

namespace Essentials.Telemetry.Windows;

/// <summary>The counters behind Task Manager. They need no rights and no driver. A counter this PC lacks reads as empty.</summary>
internal sealed class PerformanceCounters : IDisposable
{
    private const uint MoreData = 0x800007D2;
    private const uint AsDouble = 0x200, NoCap = 0x8000;

    private nint _query;

    public PerformanceCounters()
    {
        if (PdhOpenQuery(null, 0, out _query) != 0) _query = 0;
    }

    /// <summary>English names work on every Windows language.</summary>
    public nint Add(string path) => _query != 0 && PdhAddEnglishCounter(_query, path, 0, out var counter) == 0 ? counter : 0;

    public void Collect()
    {
        if (_query != 0) _ = PdhCollectQueryData(_query);
    }

    public List<(string Instance, double Value)> Read(nint counter)
    {
        var values = new List<(string, double)>();
        if (counter == 0) return values;
        uint size = 0;
        if (PdhGetFormattedCounterArray(counter, AsDouble | NoCap, ref size, out _, 0) != MoreData) return values;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, AsDouble | NoCap, ref size, out var count, buffer) != 0) return values;
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Item>(buffer + i * Marshal.SizeOf<Item>());
                if (item.Status <= 1) values.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return values;
    }

    public void Dispose()
    {
        if (_query != 0) _ = PdhCloseQuery(_query);
        _query = 0;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Item
    {
        [FieldOffset(0)] public nint Name;
        [FieldOffset(8)] public uint Status;
        [FieldOffset(16)] public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
    private static extern uint PdhOpenQuery(string? source, nint user, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern uint PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, nint items);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
