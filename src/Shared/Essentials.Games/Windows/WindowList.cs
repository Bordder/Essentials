using System.Runtime.InteropServices;
using System.Text;

namespace Essentials.Games.Windows;

/// <summary>Which processes have a window a person can see. Only asks Windows about windows.</summary>
internal static class WindowList
{
    // Smaller than any game runs at, and larger than a splash screen.
    private const int MinWidth = 640, MinHeight = 400;
    private const int ExtendedStyle = -20, Cloaked = 14;
    private const nint ToolWindow = 0x80;

    private delegate bool Visit(nint window, nint extra);

    /// <summary>The process ids, and whether one of its windows is big enough to play in.</summary>
    public static Dictionary<int, bool> Read()
    {
        var found = new Dictionary<int, bool>();
        EnumWindows((window, extra) =>
        {
            if (!IsWindowVisible(window)) return true;
            var minimised = IsIconic(window);
            if ((GetWindowLongPtr(window, ExtendedStyle) & ToolWindow) != 0) return true;
            // Windows hides the windows of suspended Store apps this way.
            if (!minimised && DwmGetWindowAttribute(window, Cloaked, out var cloaked, 4) == 0 && cloaked != 0) return true;
            _ = GetWindowThreadProcessId(window, out var process);
            var type = new StringBuilder(64);
            _ = GetClassName(window, type, type.Capacity);
            if (type.ToString() == "ApplicationFrameWindow")
            {
                // Store games live in a frame that belongs to Windows. Their own window is inside it.
                var inner = FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null);
                if (inner != 0) _ = GetWindowThreadProcessId(inner, out process);
            }
            if (process == Environment.ProcessId) return true;
            var big = !minimised && GetWindowRect(window, out var r) && r.Right - r.Left >= MinWidth && r.Bottom - r.Top >= MinHeight;
            found[process] = big || found.GetValueOrDefault(process);
            return true;
        }, 0);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit, nint extra);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? type, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect bounds);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
