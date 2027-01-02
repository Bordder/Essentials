using System.IO;
using System.Windows.Threading;
using Essentials.Core;
using Essentials.Tools.VolumeMixer.Audio;

namespace Essentials.Tools.VolumeMixer;

/// <summary>Carries out <see cref="GameLevels"/>. What to put back is in a file of its own, because it only makes sense on this PC.</summary>
internal sealed class GameVolumes
{
    private sealed class Saved { public List<AppLevel> Levels { get; set; } = []; }

    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(3), Seldom = TimeSpan.FromSeconds(30), AfterTrouble = TimeSpan.FromMinutes(5);

    private readonly AudioWorker _worker;
    private readonly SettingsStore _store;
    private readonly Action<string, Exception?> _log;
    private readonly DispatcherTimer _timer = new();
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    // Only touched on the audio thread from here on.
    private readonly GameLevels _levels;

    public GameVolumes(AudioWorker worker, string folder, Action<string, Exception?> log)
    {
        (_worker, _log) = (worker, log);
        _store = new SettingsStore(Path.Combine(folder, "put-back.json"));
        _levels = new GameLevels(_store.Load<Saved>().Levels?.Where(l => l?.App is not null) ?? []);
        _timer.Tick += (_, _) => Look();
        if (_levels.Owed.Count > 0) Look(); // Essentials closed in the middle of a game
    }

    public void Begin(IReadOnlyList<AppLevel> levels) => Look(() => _levels.Begin(levels));

    public void End() => Look(_levels.End);

    public void Stop() => _timer.Stop();

    public async Task<IReadOnlyList<AppLevel>> AppsAsync()
    {
        var apps = new TaskCompletionSource<IReadOnlyList<AppLevel>>();
        _worker.Do(audio =>
        {
            var found = audio.Read().Apps.Select(a => new AppLevel(a.App.Key, a.App.FallbackName, a.Volume, a.Muted)).ToArray();
            apps.TrySetResult(found);
        }, failed: _ => apps.TrySetResult([]), refreshFirst: true);
        return await apps.Task;
    }

    private void Look(Action? first = null)
    {
        _timer.Stop();
        _worker.Do(audio =>
        {
            first?.Invoke();
            audio.Refresh();
            var owed = _levels.Owed.ToArray();
            var changes = _levels.Look(audio.Read().Apps);
            // Saved before anything changes, so that a crash in between can't lose it.
            if (!owed.SequenceEqual(_levels.Owed)) Save();
            foreach (var change in changes)
            {
                try
                {
                    audio.SetAppVolume(change.App, (float)change.Volume);
                    audio.SetAppMuted(change.App, change.Muted);
                }
                catch (AudioException) { } // it closed this very moment
            }
            var next = _levels.IsWaiting ? Soon : _levels.Owed.Count > 0 ? Seldom : (TimeSpan?)null;
            _ui.BeginInvoke(() => LookAgain(next));
        }, failed: _ => LookAgain(AfterTrouble), refreshAfter: true);
    }

    private void LookAgain(TimeSpan? after)
    {
        _timer.Stop();
        if (after is not { } wait) return;
        _timer.Interval = wait;
        _timer.Start();
    }

    private void Save()
    {
        try { _store.Save(new Saved { Levels = [.. _levels.Owed] }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log("Could not save what to put back", error); }
    }
}
