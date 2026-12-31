using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Essentials.Core;

namespace Essentials.App;

/// <summary>
/// System-wide shortcuts through RegisterHotKey. This is deliberate: a keyboard hook would see
/// every key press, which is slow and is the kind of behaviour anti-cheat software looks for.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint NoRepeat = 0x4000;
    private static readonly nint MessageOnly = -3;

    private readonly HwndSource _window = new(new HwndSourceParameters("EssentialsHotkeys") { ParentWindow = MessageOnly });
    private readonly Dictionary<int, Action> _actions = [];
    private readonly AppLog _log;
    private int _nextId = 1;

    public HotkeyService(AppLog log)
    {
        _log = log;
        _window.AddHook(OnMessage);
    }

    /// <summary>A view of this service for one tool. Disposing it releases that tool's shortcuts.</summary>
    public ToolHotkeys ForTool(string toolId) => new(this, toolId);

    public void Dispose()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(_window.Handle, id);
        _actions.Clear();
        _window.Dispose();
    }

    private Registration? Register(string toolId, Hotkey hotkey, Action pressed)
    {
        var id = _nextId++;
        if (!RegisterHotKey(_window.Handle, id, (uint)hotkey.Modifiers | NoRepeat, (uint)hotkey.VirtualKey))
        {
            _log.Write(toolId, $"{hotkey} is not available: {new Win32Exception().Message}");
            return null;
        }
        _actions[id] = () =>
        {
            try { pressed(); }
            catch (Exception error) { _log.Write(toolId, $"{hotkey} failed", error); }
        };
        return new Registration(this, id);
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmHotkey && _actions.TryGetValue((int)wParam, out var action))
        {
            handled = true;
            action();
        }
        return 0;
    }

    private sealed class Registration(HotkeyService owner, int id) : IDisposable
    {
        public void Dispose()
        {
            if (owner._actions.Remove(id)) UnregisterHotKey(owner._window.Handle, id);
        }
    }

    public sealed class ToolHotkeys(HotkeyService owner, string toolId) : IHotkeys, IDisposable
    {
        private readonly List<IDisposable> _mine = [];

        public IDisposable? TryRegister(Hotkey hotkey, Action pressed)
        {
            var registration = owner.Register(toolId, hotkey, pressed);
            if (registration is not null) _mine.Add(registration);
            return registration;
        }

        public void Dispose()
        {
            foreach (var registration in _mine) registration.Dispose();
            _mine.Clear();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);
}
