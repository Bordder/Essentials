using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Essentials.Tools.Taskbar;

/// <summary>
/// Makes the whole taskbar partly see-through by asking Windows to draw its window at a lower opacity. Nothing is
/// loaded into Explorer. Explorer forgets it on every restart, so this puts it back, and removes it when the app exits.
/// </summary>
public sealed class TaskbarFader : IDisposable
{
    private const int ExtendedStyle = -20;
    private const nint Layered = 0x80000;

    /// <summary>The bars that are faded now, and whether this is what made them layered. After a crash they already are.</summary>
    private readonly Dictionary<nint, bool> _faded = [];
    private readonly HwndSource _listener;
    private readonly DispatcherTimer _again;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private int _percent = 100;

    public TaskbarFader()
    {
        // An invisible top-level window, because message-only windows do not get the TaskbarCreated broadcast.
        _listener = new HwndSource(new HwndSourceParameters("Essentials taskbar") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000) });
        _listener.AddHook(OnMessage);
        // The bars on other screens appear a moment after the main one.
        _again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _again.Tick += (_, _) => { _again.Stop(); ApplyToBars(); };
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
    }

    public void Apply(int percent)
    {
        // Never below 40%, so that the bar cannot be lost from sight.
        _percent = Math.Clamp(percent, 40, 100);
        ApplyToBars();
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        _again.Stop();
        Apply(100);
        _listener.Dispose();
    }

    private nint OnMessage(nint window, int message, nint wide, nint data, ref bool handled)
    {
        if ((uint)message == _taskbarCreated)
        {
            _faded.Clear();
            ApplyToBars();
            _again.Start();
        }
        return 0;
    }

    private void OnDisplaysChanged(object? sender, EventArgs e) => _listener.Dispatcher.BeginInvoke(_again.Start);

    private void ApplyToBars()
    {
        foreach (var bar in Bars("Shell_TrayWnd").Concat(Bars("Shell_SecondaryTrayWnd")))
        {
            var style = GetWindowLongPtr(bar, ExtendedStyle);
            if (_percent < 100)
            {
                var makeLayered = (style & Layered) == 0;
                if (makeLayered) SetWindowLongPtr(bar, ExtendedStyle, style | Layered);
                if (makeLayered || !_faded.ContainsKey(bar)) _faded[bar] = makeLayered;
                SetLayeredWindowAttributes(bar, 0, (byte)(_percent * 255 / 100), 2); // LWA_ALPHA
            }
            else if (_faded.Remove(bar, out var madeLayered))
            {
                SetLayeredWindowAttributes(bar, 0, 255, 2);
                if (madeLayered) SetWindowLongPtr(bar, ExtendedStyle, style & ~Layered);
            }
        }
    }

    private static IEnumerable<nint> Bars(string className)
    {
        for (nint bar = 0; (bar = FindWindowEx(0, bar, className, null)) != 0;) yield return bar;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string className, string? title);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
}
