using System.Runtime.InteropServices;
using Essentials.Helper;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace Essentials.Telemetry.Windows;

/// <summary>
/// Everything a normal program may read: Windows counters, and graphics cards through their maker's own library.
/// No administrator rights and no driver. Use it from one background thread.
/// </summary>
internal sealed class BasicSensors : IDisposable
{
    private readonly PerformanceCounters _counters = new();
    private readonly nint _load, _speed, _frequency, _gpuEngines, _gpuMemory, _diskBusy, _diskRead, _diskWrite, _energy;
    private readonly Computer _graphics = new() { IsGpuEnabled = true };
    private readonly string _graphicsName = GraphicsName();
    private readonly Action<string, Exception?> _log;
    private readonly HashSet<string> _failed = [];
    private (long Idle, long Total) _times;

    public BasicSensors(Action<string, Exception?> log)
    {
        _log = log;
        _load = _counters.Add(@"\Processor Information(*)\% Processor Utility");
        _speed = _counters.Add(@"\Processor Information(_Total)\% Processor Performance");
        _frequency = _counters.Add(@"\Processor Information(_Total)\Processor Frequency");
        _gpuEngines = _counters.Add(@"\GPU Engine(*)\Utilization Percentage");
        _gpuMemory = _counters.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        _diskBusy = _counters.Add(@"\PhysicalDisk(*)\% Disk Time");
        _diskRead = _counters.Add(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
        _diskWrite = _counters.Add(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        _energy = _counters.Add(@"\Energy Meter(*)\Power");
        _counters.Collect();
        try { _graphics.Open(); }
        catch (Exception error) { log("Could not read the graphics card directly", error); }
    }

    public string ProcessorName { get; } = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
        "ProcessorNameString", null) is string { Length: > 0 } name ? name.Trim() : "Processor";

    public List<SensorReading> Read()
    {
        _counters.Collect();
        var readings = new List<SensorReading>();
        Processor(readings);
        Graphics(readings);
        Memory(readings);
        Drives(readings);
        return readings;
    }

    public void Dispose()
    {
        _graphics.Close();
        _counters.Dispose();
    }

    private void Processor(List<SensorReading> into)
    {
        var threads = new List<double>();
        foreach (var (instance, value) in _counters.Read(_load))
        {
            var load = Math.Clamp(value, 0, 100);
            if (instance == "_Total") Add(into, ProcessorName, HardwarePart.Cpu, "Total", SensorKind.Load, load);
            else if (!instance.EndsWith("_Total")) threads.Add(load);
        }
        // Windows counters break on some PCs. The total is still known then.
        var before = _times;
        if (GetSystemTimes(out var idle, out var kernel, out var user)) _times = (idle, kernel + user); // kernel includes idle
        if (into.Count == 0 && before.Total > 0 && _times.Total > before.Total)
            Add(into, ProcessorName, HardwarePart.Cpu, "Total", SensorKind.Load, 100 - 100.0 * (_times.Idle - before.Idle) / (_times.Total - before.Total));
        if (threads.Count > 0) Add(into, ProcessorName, HardwarePart.Cpu, "Busiest core", SensorKind.Load, threads.Max());
        // Base speed times the performance figure is the real clock, boost included. Task Manager does the same.
        if (_counters.Read(_speed) is [var speed, ..] && _counters.Read(_frequency) is [var frequency, ..] && frequency.Value > 0)
            Add(into, ProcessorName, HardwarePart.Cpu, "Average clock", SensorKind.Clock, frequency.Value * speed.Value / 100);
        // The processor's own meter, in milliwatts, one per chip. Older PCs and Windows versions have none, and "_Total" stays at 0.
        var milliwatts = _counters.Read(_energy).Where(e => e.Instance.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase)).Sum(e => e.Value);
        if (milliwatts > 0) Add(into, ProcessorName, HardwarePart.Cpu, "Package", SensorKind.Power, milliwatts / 1000);
        for (var i = 0; i < threads.Count; i++) Add(into, ProcessorName, HardwarePart.Cpu, $"Thread {i + 1}", SensorKind.Load, threads[i]);
    }

    private void Graphics(List<SensorReading> into)
    {
        var direct = new List<SensorReading>();
        foreach (var card in _graphics.Hardware)
        {
            // One card that fails must not take the other card, the processor and the memory with it.
            try
            {
                HardwareReader.Update(card);
                HardwareReader.Read(card, HardwarePart.Gpu, direct);
            }
            catch (Exception error)
            {
                if (_failed.Add(card.Name)) _log($"Could not read {card.Name}", error);
            }
        }
        into.AddRange(direct);
        if (direct.Any(r => r.Kind == SensorKind.Load)) return;

        // Any card Windows knows. One card can have several 3D engines of several programs, so add them up per engine.
        var busiest = _counters.Read(_gpuEngines).Where(e => e.Instance.EndsWith("engtype_3D"))
            .GroupBy(e => e.Instance[(e.Instance.IndexOf("luid", StringComparison.Ordinal) is var at and >= 0 ? at : 0)..])
            .Select(g => g.Sum(e => e.Value)).DefaultIfEmpty(-1).Max();
        if (busiest >= 0) Add(into, _graphicsName, HardwarePart.Gpu, "3D", SensorKind.Load, Math.Min(100, busiest));
        var memory = _counters.Read(_gpuMemory).Select(m => m.Value).DefaultIfEmpty(-1).Max();
        if (memory >= 0) Add(into, _graphicsName, HardwarePart.Gpu, "Memory Used", SensorKind.Data, memory / (1 << 20));
    }

    private static void Memory(List<SensorReading> into)
    {
        var status = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status)) return;
        const double Mega = 1 << 20;
        Add(into, "Memory", HardwarePart.Memory, "In use", SensorKind.Load, status.Load);
        Add(into, "Memory", HardwarePart.Memory, "Used", SensorKind.Data, (status.Total - status.Available) / Mega);
        Add(into, "Memory", HardwarePart.Memory, "Free", SensorKind.Data, status.Available / Mega);
        Add(into, "Memory", HardwarePart.Memory, "Installed for use", SensorKind.Data, status.Total / Mega);
    }

    private void Drives(List<SensorReading> into)
    {
        Each(_diskBusy, "Busy", SensorKind.Load);
        Each(_diskRead, "Read", SensorKind.Throughput);
        Each(_diskWrite, "Write", SensorKind.Throughput);

        void Each(nint counter, string name, SensorKind kind)
        {
            foreach (var (instance, value) in _counters.Read(counter))
                if (instance != "_Total") // "0 C: D:" is disk 0 with two letters
                    Add(into, $"Drive {instance}", HardwarePart.Drive, name, kind, kind == SensorKind.Load ? Math.Clamp(value, 0, 100) : value);
        }
    }

    private static void Add(List<SensorReading> into, string hardware, HardwarePart part, string name, SensorKind kind, double value)
    {
        if (SensorReading.IsPlausible(kind, value)) into.Add(new($"windows/{part}/{hardware}/{kind}/{name}", hardware, part, name, kind, Math.Round(value, 3)));
    }

    private static string GraphicsName() => Registry.GetValue(
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000", "DriverDesc", null) as string ?? "Graphics card";

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, PageTotal, PageAvailable, VirtualTotal, VirtualAvailable, Extended;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
