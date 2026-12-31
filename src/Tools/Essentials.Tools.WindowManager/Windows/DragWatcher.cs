using System.Windows.Threading;
using Essentials.Tools.WindowManager.Logic;

namespace Essentials.Tools.WindowManager.Windows;

/// <summary>
/// Notices when a window is dragged with Shift held. Windows posts a notice to this app when any drag starts and ends;
/// nothing is loaded into the other program, and nothing is watched between drags.
/// </summary>
internal sealed class DragWatcher : IDisposable
{
    private readonly Native.WinEventProc _callback; // Kept here, or it would be collected while Windows still calls it.
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly nint _hook;
    private nint _window;
    private PixelRect _start;
    private bool _wasMaximised;
    private bool _choosing;

    /// <summary>The pointer position while choosing, or null when the zones should go away.</summary>
    public event Action<(int X, int Y)?>? Choosing;

    public event Action<nint, (int X, int Y)>? Dropped;

    public DragWatcher()
    {
        _callback = OnEvent;
        _timer.Tick += (_, _) => Update();
        _hook = Native.SetWinEventHook(Native.EventMoveSizeStart, Native.EventMoveSizeEnd, 0, _callback, 0, 0, Native.WinEventOutOfContext);
    }

    public bool IsWorking => _hook != 0;

    public void Dispose()
    {
        _timer.Stop();
        Stop();
        if (_hook != 0) Native.UnhookWinEvent(_hook);
    }

    private void OnEvent(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (eventId == Native.EventMoveSizeStart)
        {
            if (!Desktop.Shows(window) || Desktop.Metrics(window) is not { } metrics) return;
            (_window, _start, _wasMaximised) = (window, metrics.Visible, Native.IsZoomed(window));
            _timer.Start();
        }
        else if (window == _window && _window != 0)
        {
            Update();
            _timer.Stop();
            var choosing = _choosing;
            Stop();
            // After Escape the window is back where it was, so there is nothing to drop.
            var cancelled = Desktop.Metrics(window) is not { } now || (now.Visible == _start && !_wasMaximised) || (_wasMaximised && Native.IsZoomed(window));
            _window = 0;
            if (choosing && !cancelled && Native.GetCursorPos(out var point)) Dropped?.Invoke(window, (point.X, point.Y));
        }
    }

    private void Update()
    {
        var chooses = (Native.GetAsyncKeyState(Native.VkShift) & 0x8000) != 0
            && Desktop.Metrics(_window) is { } now && now.Visible != _start && (_wasMaximised || !Placement.IsResize(_start, now.Visible));
        if (chooses && Native.GetCursorPos(out var point))
        {
            _choosing = true;
            Choosing?.Invoke((point.X, point.Y));
        }
        else Stop();
    }

    private void Stop()
    {
        if (!_choosing) return;
        _choosing = false;
        Choosing?.Invoke(null);
    }
}
