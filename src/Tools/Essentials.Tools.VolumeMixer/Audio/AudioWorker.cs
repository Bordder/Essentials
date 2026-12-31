using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Essentials.Tools.VolumeMixer.Audio;

/// <summary>
/// Owns the one thread that talks to Windows audio, so a slow Bluetooth device cannot freeze the app.
/// While nobody is watching it sleeps and uses no processor time.
/// </summary>
public sealed class AudioWorker : IDisposable
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(1);

    private readonly BlockingCollection<Action> _work = [];
    private readonly Func<IAudio> _create;
    private readonly Action<Action> _toUi;
    private readonly Action<string, Exception?> _log;
    private readonly Thread _thread;
    private IAudio? _audio;
    private long _refreshed;
    private int _undelivered;
    private volatile bool _watching;
    private string? _lastProblem;

    public AudioWorker(Func<IAudio> create, Action<Action> toUi, Action<string, Exception?> log)
    {
        _create = create;
        _toUi = toUi;
        _log = log;
        _thread = new Thread(Run) { IsBackground = true, Name = "Volume Mixer audio" };
        // .NET starts new threads in the multithreaded apartment, which is what the audio interfaces want.
        _thread.Start();
    }

    /// <summary>Raised on the UI thread, about 25 times a second while watching.</summary>
    public event Action<Snapshot>? Updated;

    public void Watch(bool watching)
    {
        if (_watching == watching) return;
        _watching = watching;
        if (watching) Add(() => _refreshed = 0);
    }

    /// <summary>Does one thing on the audio thread. The failure text, written for the person, arrives on the UI thread.</summary>
    public void Do(Action<IAudio> action, Action<string> failed, bool refreshFirst = false, bool refreshAfter = false) => Add(() =>
    {
        try
        {
            _audio ??= _create();
            if (refreshFirst) _audio.Refresh();
            action(_audio);
            if (refreshAfter) _refreshed = 0;
        }
        catch (Exception error)
        {
            _log("A change failed", error);
            if (error is not AudioException) Reset();
            var message = Explain(error);
            _toUi(() => failed(message));
        }
    });

    public void Dispose()
    {
        _watching = false;
        _work.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Add(Action action)
    {
        if (!_work.IsAddingCompleted) _work.Add(action);
    }

    private void Run()
    {
        while (!_work.IsCompleted)
        {
            if (_work.TryTake(out var action, _watching ? Tick : Timeout.InfiniteTimeSpan))
            {
                action();
                // Finish everything that is waiting first, so dragging a slider stays immediate.
                if (_work.Count > 0) continue;
            }
            if (_watching) Publish();
        }
        Reset();
    }

    private void Publish()
    {
        // Skip this round when the UI is still busy with the last one.
        if (Interlocked.CompareExchange(ref _undelivered, 1, 0) != 0) return;
        Snapshot snapshot;
        try
        {
            _audio ??= _create();
            if (_refreshed == 0 || Environment.TickCount64 - _refreshed >= RefreshEvery.TotalMilliseconds)
            {
                _audio.Refresh();
                _refreshed = Environment.TickCount64;
            }
            snapshot = _audio.Read();
            _lastProblem = null;
        }
        catch (Exception error)
        {
            snapshot = Snapshot.Failed(Explain(error));
            if (snapshot.Problem != _lastProblem) _log("Could not read Windows audio", error);
            _lastProblem = snapshot.Problem;
            Reset();
            Thread.Sleep(500); // The audio service may be restarting. Trying harder will not help it.
        }
        _toUi(() =>
        {
            Interlocked.Exchange(ref _undelivered, 0);
            if (_watching) Updated?.Invoke(snapshot);
        });
    }

    /// <summary>Starts from nothing next time, which recovers from a restarted audio service.</summary>
    private void Reset()
    {
        try { _audio?.Dispose(); }
        catch (Exception error) { _log("Could not close Windows audio", error); }
        _audio = null;
        _refreshed = 0;
    }

    private static string Explain(Exception error) => error switch
    {
        AudioException => error.Message,
        COMException { HResult: unchecked((int)0x88890010) or unchecked((int)0x800706BA) or unchecked((int)0x80070426) } =>
            "The Windows Audio service isn't running. Restart the PC if it doesn't come back by itself.",
        _ => $"Windows audio reported a problem (0x{error.HResult:X8}). Details are in the Essentials log.",
    };
}
