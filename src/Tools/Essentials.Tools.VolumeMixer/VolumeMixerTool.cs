using System.Collections.Concurrent;
using System.IO;
using System.Windows.Threading;
using Essentials.Core;
using Essentials.Tools.VolumeMixer.Apps;
using Essentials.Tools.VolumeMixer.Audio;
using Essentials.Tools.VolumeMixer.UI;

namespace Essentials.Tools.VolumeMixer;

public sealed class VolumeMixerTool : ITool, IVolumesForGames
{
    private readonly Func<Action<string, Exception?>, IAudio> _createAudio;
    private readonly ConcurrentDictionary<string, bool> _logged = [];
    private IToolContext _context = null!;
    private MixerSettings _settings = null!;
    private AudioWorker _worker = null!;
    private ShortcutsModel _shortcuts = null!;
    private GameVolumes _game = null!;
    private Message? _message;

    public VolumeMixerTool() : this(log => new WindowsAudio(log)) { }

    /// <summary>Lets the page run against made-up sound devices.</summary>
    public VolumeMixerTool(Func<Action<string, Exception?>, IAudio> createAudio) => _createAudio = createAudio;

    public string Id => "volume-mixer";

    public void Start(IToolContext context)
    {
        _context = context;
        _settings = context.Settings.Load<MixerSettings>();
        var ui = Dispatcher.CurrentDispatcher;
        _worker = new AudioWorker(() => _createAudio(LogOnce), action => ui.BeginInvoke(action), context.Log);
        _shortcuts = new ShortcutsModel(context.Hotkeys, Save,
        [
            new("Switch to the next output device", () => _settings.NextDevice, v => _settings.NextDevice = v, NextDevice),
            new("Turn the app in front up", () => _settings.AppUp, v => _settings.AppUp = v, () => StepApp(1)),
            new("Turn the app in front down", () => _settings.AppDown, v => _settings.AppDown = v, () => StepApp(-1)),
            new("Mute the app in front", () => _settings.AppMute, v => _settings.AppMute = v, MuteApp),
        ]);
        _shortcuts.Start();
        _game = new GameVolumes(_worker, context.DataFolder, context.Log);
    }

    public object CreateView() => new MixerView(new MixerModel(_worker, _settings, Save), _shortcuts);

    public Task<IReadOnlyList<AppLevel>> AppsWithSoundAsync() => _game.AppsAsync();

    public void Begin(IReadOnlyList<AppLevel> levels) => _game.Begin(levels);

    public void End() => _game.End();

    public void Stop()
    {
        _game.Stop();
        _message?.Close();
        _worker.Dispose();
    }

    /// <summary>The mixer looks every second, so the same problem is written down once.</summary>
    private void LogOnce(string message, Exception? error)
    {
        if (_logged.TryAdd($"{message} {error?.HResult}", true)) _context.Log(message, error);
    }

    private void Save()
    {
        try { _context.Settings.Save(_settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _context.Log("Could not save settings", error);
        }
    }

    private void NextDevice()
    {
        var skipped = _settings.SkippedDevices.ToArray();
        Run(audio =>
        {
            var next = MixerLogic.NextDevice(audio.Read().Devices, skipped)
                ?? throw new AudioException("There is no other output device to switch to.");
            audio.MakeDefault(next.Id);
            return new(next.Name, "Output device");
        });
    }

    private void StepApp(int steps) => WithAppInFront((audio, app) =>
    {
        var volume = MixerLogic.Step(app.Volume, steps);
        audio.SetAppVolume(app.App.Key, volume);
        if (app.Muted) audio.SetAppMuted(app.App.Key, false);
        return new(app.App.FallbackName, $"{Math.Round(volume * 100)}%", volume);
    });

    private void MuteApp() => WithAppInFront((audio, app) =>
    {
        audio.SetAppMuted(app.App.Key, !app.Muted);
        return new(app.App.FallbackName, app.Muted ? "Sound on" : "Muted", app.Muted ? app.Volume : 0);
    });

    private void WithAppInFront(Func<IAudio, AppReading, Result> action)
    {
        var processId = AppInFront.ProcessId();
        Run(audio =>
        {
            var front = processId == 0 ? null : audio.Identify(processId);
            var app = MixerLogic.FindApp(audio.Read().Apps, processId, front?.Key)
                ?? throw new AudioException(front is null ? "No app is in front." : $"{front.FallbackName} isn't playing any sound.");
            return action(audio, app);
        });
    }

    private void Run(Func<IAudio, Result> action)
    {
        var ui = Dispatcher.CurrentDispatcher;
        _worker.Do(audio =>
        {
            var result = action(audio);
            ui.BeginInvoke(() => Tell(result));
        }, failed: message => Tell(new("Volume Mixer", message)), refreshFirst: true, refreshAfter: true);
    }

    private void Tell(Result result)
    {
        if (!_settings.ShowMessages) return;
        _message ??= new Message();
        _message.Show(result.Title, result.Detail, result.Level);
    }

    private sealed record Result(string Title, string Detail, double? Level = null);
}
