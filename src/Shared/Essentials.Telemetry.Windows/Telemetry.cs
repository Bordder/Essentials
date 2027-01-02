using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Essentials.Telemetry.Windows;

public enum FeatureState { Off, Starting, On, Failed }

/// <summary>
/// The one source of frame times and sensors for all three tools, so they share one helper and Windows asks once.
/// Everything here is called and raised on the UI thread. Nothing runs until a tool asks for it.
/// </summary>
public sealed class TelemetryService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan HelperReadingsLast = TimeSpan.FromSeconds(4);

    public static TelemetryService Shared { get; } = new(Application.Current.Dispatcher);

    private readonly Dispatcher _ui;
    private int _sensorUsers, _frameUsers;
    private bool _driverWanted;
    private bool _stopped;
    private CancellationTokenSource? _polling;
    private HelperLink? _helper;
    private Task<HelperLink>? _starting;
    private SensorReading[] _driverReadings = [];
    private DateTime _driverReadAt;
    private readonly HashSet<string> _logged = [];

    private TelemetryService(Dispatcher ui) => _ui = ui;

    public Action<string, Exception?> Log { get; set; } = (_, _) => { };

    public FrameHub Frames { get; } = new();
    public IReadOnlyList<SensorReading> Readings { get; private set; } = [];
    public KeyFigures Figures { get; private set; } = new();

    /// <summary>An anti-cheat that runs beside a game right now.</summary>
    public AntiCheatInfo? GameAntiCheat { get; private set; }

    /// <summary>False until the first look at the running programs. Until then nobody knows whether an anti-cheat runs.</summary>
    public bool AntiCheatChecked { get; private set; }

    public FeatureState FrameState { get; private set; }
    public string? FrameProblem { get; private set; }

    /// <summary>The person has already said yes, so <see cref="UseFrames"/> won't make Windows ask in the middle of a game.</summary>
    public bool HelperIsRunning => _helper is not null;

    public FeatureState DriverState { get; private set; }
    public string? DriverProblem { get; private set; }

    /// <summary>False when PawnIO is not installed. Null until the helper has looked.</summary>
    public bool? DriverInstalled { get; private set; }

    /// <summary>What to tell the person about the extra sensors, and what the button beside it does.</summary>
    public (string Title, string Text, string Button) DriverAdvice => DriverState switch
    {
        FeatureState.On when DriverInstalled == false => ("The PawnIO driver isn't installed",
            "Processor temperature, fans and voltages need it. Install PawnIO from its own site, then turn this off and on. It stays on the PC until you uninstall it in Windows Settings, and an anti-cheat can object to it even while this is off.",
            "Turn off"),
        FeatureState.On => ("Extra sensors are on",
            "Turn them off before you play online. To remove the driver itself, uninstall PawnIO in Windows Settings.",
            "Turn off"),
        FeatureState.Starting => ("Starting the extra sensors", "Windows asks for permission first.", "Cancel"),
        FeatureState.Failed => ("Extra sensors are off", DriverProblem ?? "", "Try again"),
        _ => ("Processor temperature, fans and voltages are off",
            "They need administrator rights and a hardware driver called PawnIO. Some anti-cheats object to such drivers, and FACEIT has blocked this one. Use it to find a problem, not while you play online.",
            "Turn on"),
    };

    /// <summary>The button beside <see cref="DriverAdvice"/>.</summary>
    public Task SwitchDriverAsync()
    {
        if (DriverState is not (FeatureState.On or FeatureState.Starting)) return TurnOnDriverAsync();
        TurnOffDriver();
        return Task.CompletedTask;
    }

    /// <summary>New readings, once a second while a tool uses them.</summary>
    public event Action? Updated;

    /// <summary>A state or problem changed.</summary>
    public event Action? Changed;

    /// <summary>Keeps sensors running until disposed.</summary>
    public IDisposable UseSensors()
    {
        _sensorUsers++;
        UpdatePolling();
        return new Use(() => { _sensorUsers--; UpdatePolling(); });
    }

    /// <summary>Turns on frame times until disposed. Windows asks for permission if the helper is not running yet.</summary>
    public IDisposable UseFrames()
    {
        _frameUsers++;
        UpdatePolling();
        if (_frameUsers == 1 || FrameState == FeatureState.Failed)
        {
            SetFrames(FeatureState.Starting);
            Sync();
        }
        return new Use(() =>
        {
            _frameUsers--;
            UpdatePolling();
            if (_frameUsers > 0) return;
            Frames.Clear();
            SetFrames(FeatureState.Off);
            Sync();
        });
    }

    /// <summary>Starts the readings that need a hardware driver. Only call this for a click.</summary>
    public async Task TurnOnDriverAsync()
    {
        if (_driverWanted || DriverState == FeatureState.Starting) return;
        SetDriver(FeatureState.Starting);
        var blocker = await Task.Run(() => AntiCheat.Find(ProcessNames(), forDriver: true));
        if (DriverState != FeatureState.Starting) return; // cancelled in the meantime
        if (blocker is not null) { SetDriver(FeatureState.Failed, Refusal(blocker)); return; }
        _driverWanted = true;
        UpdatePolling();
        Sync();
    }

    public void TurnOffDriver(string? because = null)
    {
        if (!_driverWanted && because is null && DriverState == FeatureState.Off) return;
        _driverWanted = false;
        _driverReadings = [];
        SetDriver(because is null ? FeatureState.Off : FeatureState.Failed, because);
        UpdatePolling();
        Sync();
    }

    /// <summary>Ends the helper. The app calls this through the tools when it exits.</summary>
    public async void Stop()
    {
        _stopped = true;
        _polling?.Cancel();
        if (Interlocked.Exchange(ref _helper, null) is { } helper) await helper.DisposeAsync();
    }

    private static string Refusal(AntiCheatInfo blocker) =>
        $"{blocker.Name} is running, so these readings stay off. Close it first, and never work around it.";

    // ---- The helper ----

    private async void Sync()
    {
        var command = new HelperCommand(_frameUsers > 0, _driverWanted);
        if (_stopped) return;
        if (_helper is null && _starting is null && command is { Frames: false, Sensors: false }) return;
        try
        {
            if (_helper is null)
            {
                if (_starting is not null) return; // whoever started it sends the newest wishes
                _starting = HelperLink.StartAsync();
                try { _helper = await _starting; }
                finally { _starting = null; }
                _ = ListenAsync(_helper);
                command = new HelperCommand(_frameUsers > 0, _driverWanted);
            }
            await _helper.SendAsync(command);
        }
        catch (Exception error)
        {
            HelperLost(error.Message, error is InvalidOperationException ? null : error);
        }
    }

    private async Task ListenAsync(HelperLink helper)
    {
        string? problem = null;
        try { await Task.Run(() => helper.ReadAsync(message => _ui.BeginInvoke(() => Receive(message)))); }
        catch (Exception error) when (error is IOException or ObjectDisposedException) { problem = error.Message; }
        if (_helper != helper) return; // we ended it ourselves
        _helper = null;
        await helper.DisposeAsync();
        HelperLost("The helper stopped. Turn this on again to restart it.", problem is null ? null : new IOException(problem));
    }

    private void HelperLost(string problem, Exception? error)
    {
        Log(problem, error);
        Frames.Clear();
        _driverReadings = [];
        if (_frameUsers > 0) SetFrames(FeatureState.Failed, problem);
        if (_driverWanted)
        {
            _driverWanted = false;
            SetDriver(FeatureState.Failed, problem);
            UpdatePolling();
        }
    }

    private void Receive(HelperMessage message)
    {
        if (message.Now is { } now && _frameUsers > 0)
        {
            Frames.Add(message.Frames ?? [], now);
            if (FrameState != FeatureState.On) SetFrames(FeatureState.On);
        }
        if (message.FrameProblem is { } frameProblem && _frameUsers > 0)
        {
            LogOnce($"Frame times: {frameProblem}");
            SetFrames(FeatureState.Failed, $"Windows refused to share frame times: {frameProblem}");
        }
        if (message.SensorProblem is { } sensorProblem && _driverWanted)
        {
            LogOnce($"Sensors: {sensorProblem}");
            TurnOffDriver($"Could not read the sensors: {sensorProblem}");
        }
        if (message.LogText is { } text) LogOnce(text);
        if (message.Sensors is { } sensors && _driverWanted)
        {
            _driverReadings = sensors;
            _driverReadAt = DateTime.UtcNow;
            var installed = message.Driver == true;
            if (DriverState != FeatureState.On || DriverInstalled != installed)
            {
                DriverInstalled = installed;
                SetDriver(FeatureState.On);
            }
        }
    }

    /// <summary>The helper repeats a problem as long as it lasts.</summary>
    private void LogOnce(string text)
    {
        if (_logged.Add(text)) Log(text, null);
    }

    private void SetFrames(FeatureState state, string? problem = null)
    {
        (FrameState, FrameProblem) = (state, problem);
        Changed?.Invoke();
    }

    private void SetDriver(FeatureState state, string? problem = null)
    {
        (DriverState, DriverProblem) = (state, problem);
        Changed?.Invoke();
    }

    // ---- Sensors a normal program may read, and the anti-cheat watch ----

    private void UpdatePolling()
    {
        var needed = _sensorUsers > 0 || _frameUsers > 0 || _driverWanted;
        if (needed == _polling is not null) return;
        if (needed)
        {
            _polling = new CancellationTokenSource();
            var stop = _polling.Token;
            _ = Task.Run(() => PollAsync(stop));
        }
        else
        {
            _polling!.Cancel();
            _polling = null;
            AntiCheatChecked = false;
        }
    }

    private async Task PollAsync(CancellationToken stop)
    {
        try
        {
            using var sensors = new BasicSensors(Log);
            using var timer = new PeriodicTimer(Interval);
            var failing = false;
            do
            {
                var names = ProcessNames();
                List<SensorReading> readings = [];
                try { readings = sensors.Read(); failing = false; }
                catch (Exception error)
                {
                    if (!failing) Log("Could not read sensors", error);
                    failing = true;
                }
                _ = _ui.BeginInvoke(() => { if (!stop.IsCancellationRequested) Publish(readings, names, sensors.ProcessorName); });
            }
            while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Log("Sensors stopped", error); }
    }

    private void Publish(List<SensorReading> readings, string[] processes, string processorName)
    {
        if (_driverWanted && AntiCheat.Find(processes, forDriver: true) is { } blocker) TurnOffDriver(Refusal(blocker));

        if (DateTime.UtcNow - _driverReadAt < HelperReadingsLast)
        {
            // Both sources describe the same processor, so list it once.
            readings = SensorReading.Merge(readings, _driverReadings.Select(r => r.Part == HardwarePart.Cpu ? r with { Hardware = processorName } : r));
        }
        Readings = readings;
        Figures = KeyFigures.From(readings);

        var game = AntiCheat.Find(processes, forDriver: false);
        var changed = game?.Name != GameAntiCheat?.Name;
        GameAntiCheat = game;
        AntiCheatChecked = true;
        if (changed) Changed?.Invoke();
        Updated?.Invoke();
    }

    /// <summary>Windows lists names without opening the programs, so games are never touched.</summary>
    private static string[] ProcessNames()
    {
        var processes = Process.GetProcesses();
        try { return [.. processes.Select(p => p.ProcessName)]; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    private sealed class Use(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
