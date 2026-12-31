using System.Runtime.InteropServices;

namespace Essentials.Tools.VolumeMixer.Apps;

internal static class AppInFront
{
    /// <summary>The process behind the window the person is using, or 0.</summary>
    public static uint ProcessId()
    {
        var window = GetForegroundWindow();
        if (window == 0) return 0;
        // Store apps sit inside a frame that belongs to Windows. The app is the window within it.
        var inner = FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null);
        _ = GetWindowThreadProcessId(inner != 0 ? inner : window, out var processId);
        return processId;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
    private static extern nint FindWindowEx(nint parent, nint after, string? className, string? title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
