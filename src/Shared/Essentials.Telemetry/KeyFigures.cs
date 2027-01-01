namespace Essentials.Telemetry;

/// <summary>The handful of numbers people look at first. Null means this PC does not report it right now. Memory is in MB.</summary>
public sealed record KeyFigures
{
    public double? CpuLoad { get; init; }
    public double? BusiestCoreLoad { get; init; }
    public double? CpuTemperature { get; init; }
    public double? CpuPower { get; init; }
    public double? CpuClock { get; init; }
    public double? GpuLoad { get; init; }
    public double? GpuTemperature { get; init; }
    public double? GpuPower { get; init; }
    public double? GpuClock { get; init; }
    public double? GpuFan { get; init; }
    public double? VideoMemoryUsed { get; init; }
    public double? VideoMemoryTotal { get; init; }
    public double? MemoryUsed { get; init; }
    public double? MemoryTotal { get; init; }

    private static readonly string[] TotalMemory = ["GPU Memory Total", "Memory Total", "D3D Dedicated Memory Total"];

    public static KeyFigures From(IReadOnlyList<SensorReading> readings)
    {
        // A processor's built-in graphics must not hide the real card.
        var gpu = readings.Where(r => r.Part == HardwarePart.Gpu)
            .GroupBy(r => r.Hardware)
            .OrderByDescending(g => Find(g, SensorKind.Data, TotalMemory) ?? 0)
            .FirstOrDefault()?.ToArray() ?? [];
        var cpu = readings.Where(r => r.Part == HardwarePart.Cpu).ToArray();
        var memory = readings.Where(r => r.Part == HardwarePart.Memory).ToArray();

        return new KeyFigures
        {
            CpuLoad = Find(cpu, SensorKind.Load, "Total"),
            BusiestCoreLoad = Find(cpu, SensorKind.Load, "Busiest core"),
            CpuTemperature = Find(cpu, SensorKind.Temperature, "Core (Tctl/Tdie)", "Core (Tdie)", "CPU Package", "Core (Tctl)", "Core Max", "CPU Cores")
                ?? cpu.Where(r => r.Kind == SensorKind.Temperature && !r.Name.Contains("Distance")).Max(r => (double?)r.Value),
            CpuPower = Find(cpu, SensorKind.Power, "CPU Package", "Package"),
            CpuClock = Find(cpu, SensorKind.Clock, "Average clock"),
            GpuLoad = Find(gpu, SensorKind.Load, "GPU Core", "3D", "D3D 3D"),
            GpuTemperature = Find(gpu, SensorKind.Temperature, "GPU Core") ?? First(gpu, SensorKind.Temperature),
            GpuPower = Find(gpu, SensorKind.Power, "GPU Package", "GPU Power", "GPU Core") ?? First(gpu, SensorKind.Power),
            GpuClock = Find(gpu, SensorKind.Clock, "GPU Core"),
            GpuFan = First(gpu, SensorKind.Fan),
            VideoMemoryUsed = Find(gpu, SensorKind.Data, "GPU Memory Used", "Memory Used", "D3D Dedicated Memory Used"),
            VideoMemoryTotal = Find(gpu, SensorKind.Data, TotalMemory),
            MemoryUsed = Find(memory, SensorKind.Data, "Used"),
            MemoryTotal = Find(memory, SensorKind.Data, "Installed for use"),
        };
    }

    public static KeyFigures Average(IReadOnlyList<KeyFigures> samples)
    {
        double? Mean(Func<KeyFigures, double?> pick) => samples.Average(pick);
        return new KeyFigures
        {
            CpuLoad = Mean(s => s.CpuLoad), BusiestCoreLoad = Mean(s => s.BusiestCoreLoad),
            CpuTemperature = Mean(s => s.CpuTemperature), CpuPower = Mean(s => s.CpuPower), CpuClock = Mean(s => s.CpuClock),
            GpuLoad = Mean(s => s.GpuLoad), GpuTemperature = Mean(s => s.GpuTemperature), GpuPower = Mean(s => s.GpuPower),
            GpuClock = Mean(s => s.GpuClock), GpuFan = Mean(s => s.GpuFan),
            VideoMemoryUsed = Mean(s => s.VideoMemoryUsed), VideoMemoryTotal = Mean(s => s.VideoMemoryTotal),
            MemoryUsed = Mean(s => s.MemoryUsed), MemoryTotal = Mean(s => s.MemoryTotal),
        };
    }

    private static double? Find(IEnumerable<SensorReading> readings, SensorKind kind, params string[] names) =>
        names.Select(name => readings.FirstOrDefault(r => r.Kind == kind && r.Name == name)?.Value).FirstOrDefault(v => v is not null);

    private static double? First(IEnumerable<SensorReading> readings, SensorKind kind) => readings.FirstOrDefault(r => r.Kind == kind)?.Value;
}
