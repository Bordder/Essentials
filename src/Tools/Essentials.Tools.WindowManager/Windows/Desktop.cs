using System.Text;
using Essentials.Tools.WindowManager.Logic;

namespace Essentials.Tools.WindowManager.Windows;

/// <param name="Area">The whole screen.</param>
/// <param name="WorkArea">The screen without the taskbar.</param>
public sealed record Screen(string Device, PixelRect Area, PixelRect WorkArea, bool IsMain);

/// <summary>Reads what is on the desktop. Changes nothing.</summary>
internal static class Desktop
{
    private const int FrameBounds = 9, Cloaked = 14;
    private const uint Owner = 4, NearestMonitor = 2;

    /// <summary>All screens, from left to right.</summary>
    public static IReadOnlyList<Screen> Screens()
    {
        var screens = new List<Screen>();
        Native.EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            if (ReadScreen(monitor) is { } screen) screens.Add(screen);
            return true;
        }, 0);
        return [.. screens.OrderBy(s => s.Area.X).ThenBy(s => s.Area.Y)];
    }

    public static Screen? ScreenOf(nint window) => ReadScreen(Native.MonitorFromWindow(window, NearestMonitor));

    public static Screen? ScreenAt(int x, int y) => ReadScreen(Native.MonitorFromPoint(new Native.Point { X = x, Y = y }, NearestMonitor));

    /// <summary>The windows a person would name, front to back.</summary>
    public static IReadOnlyList<nint> Windows()
    {
        var windows = new List<nint>();
        Native.EnumWindows((window, _) =>
        {
            if (Shows(window)) windows.Add(window);
            return true;
        }, 0);
        return windows;
    }

    public static bool Shows(nint window)
    {
        // Most of the hundreds of top-level windows are invisible, so rule those out first.
        if (!Native.IsWindowVisible(window)) return false;
        var style = Native.GetWindowLongPtr(window, Native.GwlExStyle);
        return WindowFilter.Shows(new WindowFacts(Title(window), ClassName(window), Visible: true,
            Cloaked: Native.DwmGetWindowAttribute(window, Cloaked, out int cloaked, 4) == 0 && cloaked != 0,
            Owned: Native.GetWindow(window, Owner) != 0,
            ToolWindow: (style & Native.WsExToolWindow) != 0,
            AppWindow: (style & Native.WsExAppWindow) != 0,
            NoActivate: (style & Native.WsExNoActivate) != 0));
    }

    public static string Title(nint window)
    {
        var text = new StringBuilder(512);
        Native.GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    public static bool IsPinned(nint window) => (Native.GetWindowLongPtr(window, Native.GwlExStyle) & Native.WsExTopmost) != 0;

    public static WindowMetrics? Metrics(nint window)
    {
        if (!Native.GetWindowRect(window, out var outer) || !Native.GetClientRect(window, out var content)) return null;
        var rect = outer.ToPixels();
        var visible = Native.DwmGetWindowAttribute(window, FrameBounds, out Native.Rect frame, 16) == 0 ? frame.ToPixels() : rect;
        if (visible.Width <= 0 || visible.Height <= 0) visible = rect;
        return new WindowMetrics(rect, visible, content.Right, content.Bottom);
    }

    /// <summary>The program file behind a window, or null when Windows will not say.</summary>
    public static string? ProgramOf(nint window)
    {
        Native.GetWindowThreadProcessId(window, out var process);
        if (ClassName(window) == "ApplicationFrameWindow")
        {
            // Store apps sit in a frame that belongs to Windows. The app itself is the child with another process.
            var frame = process;
            Native.EnumChildWindows(window, (child, _) =>
            {
                Native.GetWindowThreadProcessId(child, out var owner);
                if (owner == frame) return true;
                process = owner;
                return false;
            }, 0);
        }
        // The least right there is. It cannot read or change the program.
        const uint queryLimitedInformation = 0x1000;
        var handle = Native.OpenProcess(queryLimitedInformation, false, process);
        if (handle == 0) return null;
        try
        {
            var path = new StringBuilder(1024);
            var length = path.Capacity;
            return Native.QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally { Native.CloseHandle(handle); }
    }

    private static string ClassName(nint window)
    {
        var text = new StringBuilder(256);
        Native.GetClassName(window, text, text.Capacity);
        return text.ToString();
    }

    private static Screen? ReadScreen(nint monitor)
    {
        var info = new Native.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfo>() };
        return Native.GetMonitorInfo(monitor, ref info)
            ? new Screen(info.Device, info.Monitor.ToPixels(), info.Work.ToPixels(), (info.Flags & 1) != 0)
            : null;
    }
}
