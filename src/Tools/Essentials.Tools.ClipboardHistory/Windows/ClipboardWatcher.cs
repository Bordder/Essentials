using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>
/// Waits for Windows to say that the clipboard changed and reads it. It has a thread of its own, because an app that
/// hangs while handing over its copy would otherwise freeze Essentials too.
/// </summary>
internal sealed class ClipboardWatcher : IDisposable
{
    private const int ClipboardUpdate = 0x031D;
    private const nint MessageOnly = -3;
    private const int MaxTries = 25;

    private readonly Action<ReadResult, ClipboardContent?> _arrived;
    private readonly Action<string, Exception?> _log;
    private readonly Dispatcher _dispatcher;
    private HwndSource _window = null!;
    private ClipboardReader _reader = null!;
    private DispatcherTimer _timer = null!;
    private int _tries;
    private volatile IReadOnlyList<string> _ignored;
    private volatile bool _pictures;

    /// <param name="arrived">Called on the watcher's thread.</param>
    public ClipboardWatcher(IReadOnlyList<string> ignored, bool pictures, Action<ReadResult, ClipboardContent?> arrived, Action<string, Exception?> log)
    {
        (_ignored, _pictures, _arrived, _log) = (ignored, pictures, arrived, log);
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try { Open(); }
            catch (Exception error)
            {
                ready.SetException(error);
                return;
            }
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Clipboard history" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _dispatcher = ready.Task.GetAwaiter().GetResult();
    }

    public void Update(IReadOnlyList<string> ignored, bool pictures) => (_ignored, _pictures) = (ignored, pictures);

    private void Open()
    {
        _reader = new ClipboardReader();
        _window = new HwndSource(new HwndSourceParameters("Essentials clipboard history") { ParentWindow = MessageOnly, WindowStyle = 0 });
        _window.AddHook(OnMessage);
        _timer = new DispatcherTimer(DispatcherPriority.Normal);
        _timer.Tick += (_, _) => Read();
        if (!AddClipboardFormatListener(_window.Handle)) throw new Win32Exception();
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == ClipboardUpdate)
        {
            // Some apps change the clipboard several times for one copy. Only the last state counts.
            _tries = 0;
            Wait(50);
        }
        return 0;
    }

    private void Wait(int milliseconds)
    {
        _timer.Stop();
        _timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _timer.Start();
    }

    private void Read()
    {
        _timer.Stop();
        try
        {
            var (result, content) = _reader.Read(_window.Handle, _ignored, _pictures);
            if (result != ReadResult.Busy) _arrived(result, content);
            else if (++_tries < MaxTries) Wait(40);
            else _log("Another app kept the clipboard open, so one copy was missed", null);
        }
        catch (Exception error)
        {
            // A broken picture from another app must not end the history.
            _log("Could not read a copy", error);
            _arrived(ReadResult.Other, null);
        }
    }

    public void Dispose()
    {
        _dispatcher.BeginInvoke(() =>
        {
            _timer.Stop();
            RemoveClipboardFormatListener(_window.Handle);
            _window.Dispose();
            _dispatcher.InvokeShutdown();
        });
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint window);
}
