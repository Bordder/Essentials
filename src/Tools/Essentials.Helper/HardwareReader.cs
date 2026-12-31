using Essentials.Telemetry;
using LibreHardwareMonitor.Hardware;

namespace Essentials.Helper;

/// <summary>Translates LibreHardwareMonitor's readings. The app compiles this file too, for graphics cards. It never sets a fan or any control.</summary>
internal static class HardwareReader
{
    public static void Read(IHardware hardware, HardwarePart part, List<SensorReading> into)
    {
        Collect(hardware, hardware.Name, part, into);
        foreach (var chip in hardware.SubHardware) Collect(chip, hardware.Name, part, into);
    }

    public static void Update(IHardware hardware)
    {
        hardware.Update();
        foreach (var chip in hardware.SubHardware) chip.Update();
    }

    private static void Collect(IHardware source, string name, HardwarePart part, List<SensorReading> into)
    {
        foreach (var sensor in source.Sensors)
        {
            if (sensor.Value is not { } raw || Kind(sensor.SensorType) is not { } kind) continue;
            double value = sensor.SensorType == SensorType.Data ? raw * 1024.0 : raw;
            if (SensorReading.IsPlausible(kind, value))
                into.Add(new SensorReading(sensor.Identifier.ToString(), name, part, sensor.Name, kind, Math.Round(value, 4)));
        }
    }

    private static SensorKind? Kind(SensorType type) => type switch
    {
        SensorType.Temperature => SensorKind.Temperature,
        SensorType.Load or SensorType.Level => SensorKind.Load,
        SensorType.Clock => SensorKind.Clock,
        SensorType.Power => SensorKind.Power,
        SensorType.Fan => SensorKind.Fan,
        SensorType.Voltage => SensorKind.Voltage,
        SensorType.Current => SensorKind.Current,
        SensorType.Control => SensorKind.Control,
        SensorType.Data or SensorType.SmallData => SensorKind.Data,
        SensorType.Throughput => SensorKind.Throughput,
        _ => null,
    };
}
