using System.Globalization;

namespace Essentials.Telemetry;

public enum HardwarePart { Cpu, Gpu, Memory, Board, Drive }

/// <summary>Data is in megabytes and Throughput in bytes per second. The rest use their usual unit.</summary>
public enum SensorKind { Temperature, Load, Clock, Power, Fan, Voltage, Current, Control, Data, Throughput }

public sealed record SensorReading(string Id, string Hardware, HardwarePart Part, string Name, SensorKind Kind, double Value)
{
    /// <summary>Boards report unconnected probes as 0, -55 or 127 and more degrees. Showing those would only scare people.</summary>
    public static bool IsPlausible(SensorKind kind, double value) =>
        double.IsFinite(value) && (kind != SensorKind.Temperature || value is > 0 and < 127);

    /// <summary>
    /// Adds the extra sensors to what Windows reports. Without its driver the library calls the processor's power 0 W, and
    /// with it the chip's total would be listed twice, so Windows' own total wins.
    /// </summary>
    public static List<SensorReading> Merge(IReadOnlyList<SensorReading> windows, IEnumerable<SensorReading> extra)
    {
        var known = windows.Any(IsCpuPower);
        return [.. windows, .. extra.Where(r => !IsCpuPower(r) || (r.Value > 0 && !(known && r.Name is ("Package" or "CPU Package"))))];

        static bool IsCpuPower(SensorReading r) => r is { Part: HardwarePart.Cpu, Kind: SensorKind.Power };
    }
}

public static class SensorText
{
    public static string Unit(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => "°C",
        SensorKind.Load or SensorKind.Control => "%",
        SensorKind.Clock => "MHz",
        SensorKind.Power => "W",
        SensorKind.Fan => "RPM",
        SensorKind.Voltage => "V",
        SensorKind.Current => "A",
        SensorKind.Data => "MB",
        _ => "B/s",
    };

    public static string Format(SensorKind kind, double value) => kind switch
    {
        SensorKind.Data when Math.Abs(value) >= 1024 => $"{Number(value / 1024, 1)} GB",
        SensorKind.Throughput when Math.Abs(value) >= 1 << 20 => $"{Number(value / (1 << 20), 1)} MB/s",
        SensorKind.Throughput => $"{Number(value / 1024, 0)} KB/s",
        SensorKind.Voltage => $"{Number(value, 3)} V",
        SensorKind.Fan or SensorKind.Clock or SensorKind.Data => $"{Number(value, 0)} {Unit(kind)}",
        _ => $"{Number(value, 1)} {Unit(kind)}",
    };

    private static string Number(double value, int decimals) => value.ToString("F" + decimals, CultureInfo.InvariantCulture);
}

/// <summary>One sensor over time.</summary>
public sealed class SensorRow(SensorReading first, int capacity)
{
    private readonly Queue<double> _recent = new();
    private double _sum;
    private long _count;

    public SensorReading Info { get; } = first;
    public double? Now { get; private set; }
    public double Lowest { get; private set; }
    public double Highest { get; private set; }
    public double Average => _count == 0 ? 0 : _sum / _count;
    public IReadOnlyCollection<double> Recent => _recent;

    internal void Add(double value)
    {
        Now = value;
        Lowest = _count == 0 ? value : Math.Min(Lowest, value);
        Highest = _count == 0 ? value : Math.Max(Highest, value);
        _sum += value;
        _count++;
        _recent.Enqueue(value);
        if (_recent.Count > capacity) _recent.Dequeue();
    }

    internal void Miss() => Now = null;

    internal void Reset()
    {
        _sum = 0;
        _count = 0;
        if (Now is { } now) { Lowest = Highest = _sum = now; _count = 1; }
    }
}

public sealed class SensorHistory(int capacity)
{
    private readonly Dictionary<string, SensorRow> _byId = [];
    private readonly List<SensorRow> _rows = [];

    /// <summary>Rows never leave, so lowest and highest values survive a sensor that drops out.</summary>
    public IReadOnlyList<SensorRow> Rows => _rows;

    public void Add(IReadOnlyList<SensorReading> readings)
    {
        foreach (var row in _rows) row.Miss();
        foreach (var reading in readings)
        {
            if (!_byId.TryGetValue(reading.Id, out var row))
            {
                _byId[reading.Id] = row = new SensorRow(reading, capacity);
                _rows.Add(row);
            }
            row.Add(reading.Value);
        }
    }

    public void Reset()
    {
        foreach (var row in _rows) row.Reset();
    }
}

/// <summary>Writes readings as CSV. The columns are the sensors that exist when the log starts.</summary>
public sealed class SensorLog
{
    private readonly TextWriter _writer;
    private readonly string[] _ids;

    public SensorLog(TextWriter writer, IReadOnlyList<SensorReading> sensors)
    {
        _writer = writer;
        _ids = [.. sensors.Select(s => s.Id)];
        _writer.WriteLine(string.Join(',', sensors.Select(s => Quote($"{s.Hardware} {s.Name} ({SensorText.Unit(s.Kind)})")).Prepend("Time")));
    }

    public void Add(DateTime time, IReadOnlyList<SensorReading> readings)
    {
        var values = new Dictionary<string, double>();
        foreach (var reading in readings) values[reading.Id] = reading.Value;
        _writer.WriteLine(string.Join(',', _ids
            .Select(id => values.TryGetValue(id, out var v) ? v.ToString("0.###", CultureInfo.InvariantCulture) : "")
            .Prepend(time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))));
        _writer.Flush();
    }

    private static string Quote(string text) => text.AsSpan().ContainsAny(',', '"') ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
}
