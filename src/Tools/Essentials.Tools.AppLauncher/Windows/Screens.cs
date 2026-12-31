using System.Runtime.InteropServices;

namespace Essentials.Tools.AppLauncher;

internal static class Screens
{
    /// <summary>True during a fullscreen game or presentation. Windows answers this. Nothing looks at the game.</summary>
    public static bool FullscreenAppIsRunning() =>
        SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4 or 7;

    /// <summary>Puts the window near the top of the screen with the mouse on it.</summary>
    public static void PlaceOnActiveScreen(nint window, double width)
    {
        GetCursorPos(out var mouse);
        var screen = MonitorFromPoint(mouse, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(screen, ref info)) return;
        var scale = GetDpiForMonitor(screen, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        var area = info.Work;
        var left = area.Left + (int)((area.Right - area.Left - width * scale) / 2);
        var top = area.Top + (int)((area.Bottom - area.Top) * 0.18);
        const uint noSizeNoOrderNoActivate = 0x1 | 0x4 | 0x10;
        // Twice: crossing to a screen with another scale resizes the window and shifts it.
        SetWindowPos(window, 0, left, top, 0, 0, noSizeNoOrderNoActivate);
        SetWindowPos(window, 0, left, top, 0, 0, noSizeNoOrderNoActivate);
    }

    public static void RoundCorners(nint window)
    {
        var round = 2;
        _ = DwmSetWindowAttribute(window, 33, ref round, 4); // Windows 11 only. Also adds the shadow.
    }

    /// <summary>Keeps the launcher out of Alt+Tab.</summary>
    public static void HideFromSwitcher(nint window)
    {
        const int extendedStyle = -20, toolWindow = 0x80;
        _ = SetWindowLongPtr(window, extendedStyle, GetWindowLongPtr(window, extendedStyle) | toolWindow);
    }

    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int process);

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
