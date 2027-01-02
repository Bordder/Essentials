using System.IO;
using Essentials.Core;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.HardwareMonitor;

public sealed class HardwareMonitorTool : ITool
{
    private const int MinutesKept = 5;

    private readonly TelemetryService _telemetry = TelemetryService.Shared;
    private IToolContext _context = null!;
    private Session? _session;
    private IDisposable? _sessionSensors, _sessionWork;

    public string Id => "hardware-monitor";

    public SensorHistory History { get; } = new(MinutesKept * 60);
    public string LogFolder => Path.Combine(_context.DataFolder, "logs");
    public Session? Current => _session;

    public void Start(IToolContext context)
    {
        _context = context;
        _telemetry.Log = context.Log;
        _telemetry.Updated += OnUpdated;
    }

    public object CreateView() => new HardwareMonitorView(this);

    public void Stop()
    {
        if (_session?.IsRunning == true) EndSession();
        _telemetry.Updated -= OnUpdated;
        _telemetry.Stop();
    }

    /// <summary>Logs every sensor once a second, and keeps the samples that the verdict is based on.</summary>
    public void BeginSession()
    {
        Directory.CreateDirectory(LogFolder);
        _session = new Session(Path.Combine(LogFolder, $"{DateTime.Now:yyyy-MM-dd HH.mm.ss}.csv"), _telemetry.Readings);
        _sessionSensors = _telemetry.UseSensors();
        _sessionWork = Work.Begin("Hardware Monitor is logging a session");
    }

    public void EndSession()
    {
        _session?.End();
        _sessionSensors?.Dispose();
        _sessionSensors = null;
        _sessionWork?.Dispose();
        _sessionWork = null;
    }

    private void OnUpdated()
    {
        History.Add(_telemetry.Readings);
        if (_session is not { IsRunning: true }) return;
        try { _session.Add(_telemetry.Readings, _telemetry.Figures); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _context.Log("Could not write the session log", error);
            EndSession();
            _session.Problem = $"The log stopped: {error.Message}";
        }
    }
}

public sealed class Session(string file, IReadOnlyList<SensorReading> sensors)
{
    private readonly List<KeyFigures> _samples = [];
    private readonly DateTime _started = DateTime.Now;
    private StreamWriter? _writer;
    private SensorLog? _log;
    private DateTime? _ended;

    public string File { get; } = file;
    public bool IsRunning => _ended is null;
    public TimeSpan Length => (_ended ?? DateTime.Now) - _started;
    public string? Problem { get; set; }
    public IReadOnlyList<Finding> Findings => Diagnosis.Of(_samples);

    public void Add(IReadOnlyList<SensorReading> readings, KeyFigures figures)
    {
        _writer ??= new StreamWriter(File);
        _log ??= new SensorLog(_writer, sensors.Count > 0 ? sensors : readings);
        _log.Add(DateTime.Now, readings);
        _samples.Add(figures);
    }

    public void End()
    {
        _ended ??= DateTime.Now;
        try { _writer?.Dispose(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Problem = $"The end of the log is missing: {error.Message}"; }
        _writer = null;
    }
}
