using Essentials.Telemetry;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using Microsoft.Win32;

namespace Essentials.Helper;

/// <summary>
/// Processor, motherboard and drive sensors. The first two go through the PawnIO driver when it is installed.
/// Created only while the person has them switched on.
/// </summary>
internal sealed class DriverSensors : IDisposable
{
    // Asking a drive for its health is slow and can keep it awake.
    private const int DriveEvery = 30;

    // Memory modules stay off: reading them means scanning the bus that also carries RGB and board controllers.
    private readonly Computer _computer = new();
    private readonly HashSet<string> _problems = [];
    private int _round;

    public DriverSensors()
    {
        _computer.Open();
        Try("Processor", () => _computer.IsCpuEnabled = true);
        Try("Motherboard", () => _computer.IsMotherboardEnabled = true);
        Try("Drives", () => _computer.IsStorageEnabled = true);
        Try("Intel graphics", () => _computer.IsGpuEnabled = true); // the library only finds it next to the processor
    }

    /// <summary>What could not be read, for the log. One part that fails must not hide the others.</summary>
    public string? Problems => _problems.Count == 0 ? null : string.Join(Environment.NewLine, _problems);

    /// <summary>Asked fresh, because the library remembers its first answer and the person may install PawnIO meanwhile.</summary>
    public static bool DriverInstalled
    {
        get
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            return key is not null || PawnIo.IsInstalled;
        }
    }

    public SensorReading[] Read()
    {
        var readings = new List<SensorReading>();
        foreach (var hardware in _computer.Hardware)
        {
            HardwarePart? part = hardware.HardwareType switch
            {
                HardwareType.Cpu => HardwarePart.Cpu,
                HardwareType.GpuIntel => HardwarePart.Gpu,
                HardwareType.Storage => HardwarePart.Drive,
                HardwareType.Motherboard => HardwarePart.Board,
                _ => null, // the app reads other graphics cards itself
            };
            if (part is null) continue;
            Try(hardware.Name, () =>
            {
                if (part != HardwarePart.Drive || _round % DriveEvery == 0) HardwareReader.Update(hardware);
                HardwareReader.Read(hardware, part.Value, readings);
            });
        }
        _round++;
        // The app has its own load figures, which match Task Manager.
        return [.. readings.Where(r => r.Part != HardwarePart.Cpu || r.Kind != SensorKind.Load)];
    }

    public void Dispose() => _computer.Close();

    private void Try(string part, Action action)
    {
        try { action(); }
        catch (Exception error) { _problems.Add($"{part}: {error}"); }
    }
}
