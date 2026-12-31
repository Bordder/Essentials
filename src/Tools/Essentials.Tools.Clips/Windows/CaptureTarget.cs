using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Essentials.Tools.Clips.Engine;

namespace Essentials.Tools.Clips.Windows;

/// <summary>A screen or window that can be recorded.</summary>
public sealed record CaptureTarget(bool IsScreen, nint Handle, string Name, string App, int Width, int Height, int ProcessId)
{
    public bool StillExists => IsScreen ? Screens().Exists(screen => screen.Handle == Handle) : IsWindow(Handle);
    public string Kind => IsScreen ? "Screens" : "Windows";

    /// <summary>
    /// The FFmpeg chain for it. This is Windows' own screen capture, the same as Snipping Tool
    /// uses. Nothing is opened, hooked or loaded in the game.
    /// </summary>
    public string Chain(int fps, bool cursor, int maxHeight)
    {
        var (width, height) = ClipMath.Scale(Width, Height, maxHeight);
        // Asking for more than needed: a cap equal to the frame rate makes 144 Hz screens deliver only 48.
        return $"gfxcapture={(IsScreen ? "hmonitor" : "hwnd")}={(ulong)Handle}:capture_cursor={(cursor ? 1 : 0)}:max_framerate={fps * 2}" +
               $":width={width}:height={height}:resize_mode=scale_aspect:scale_mode=bicubic";
    }

    public static List<CaptureTarget> All()
    {
        var found = Screens();
        var names = ProcessNames();
        var own = Environment.ProcessId;
        EnumWindows((window, _) =>
        {
            if (Describe(window, names) is { } target && target.ProcessId != own) found.Add(target);
            return true;
        }, 0);
        return found;
    }

    public static List<CaptureTarget> Screens()
    {
        var found = new List<(bool Main, int Left, CaptureTarget Target)>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref info)) return true;
            var (width, height) = (info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top);
            found.Add(((info.Flags & 1) != 0, info.Monitor.Left, new CaptureTarget(true, monitor, "", "", width, height, 0)));
            return true;
        }, 0);
        return [.. found.OrderByDescending(s => s.Main).ThenBy(s => s.Left).Select((s, i) =>
            s.Target with { Name = $"{(i == 0 ? "Main screen" : $"Screen {i + 1}")} ({s.Target.Width} × {s.Target.Height})" })];
    }

    private static CaptureTarget? Describe(nint window, Dictionary<int, string> names)
    {
        if (!IsWindowVisible(window) || IsIconic(window)) return null;
        // Tool windows, and store apps that are suspended and only look visible.
        if ((GetWindowLongPtr(window, -20) & 0x80) != 0) return null;
        if (DwmGetWindowAttribute(window, 14, out var cloaked, 4) == 0 && cloaked != 0) return null;
        var title = new StringBuilder(256);
        if (GetWindowText(window, title, title.Capacity) == 0) return null;
        if (!GetClientRect(window, out var area) || area.Right < 100 || area.Bottom < 100) return null;
        GetWindowThreadProcessId(window, out var process);
        var app = names.GetValueOrDefault(process, "");
        if (app is "TextInputHost" || app == "explorer" && title.ToString() == "Program Manager") return null;
        return new CaptureTarget(false, window, title.ToString(), app, area.Right, area.Bottom, process);
    }

    /// <summary>What the person is using right now. A clip is named after it.</summary>
    public static string ForegroundName()
    {
        var window = GetForegroundWindow();
        if (window == 0) return "";
        GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId) return "";
        var title = new StringBuilder(256);
        GetWindowText(window, title, title.Capacity);
        var app = ProcessNames().GetValueOrDefault(process, "");
        return FriendlyName(title.ToString(), app);
    }

    /// <summary>Game windows are titled with the game's name. Browsers and editors put the page first, so their app name is better.</summary>
    public static string FriendlyName(string title, string app)
    {
        if (app.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return "Desktop";
        var clean = title.Trim();
        return clean.Length is > 0 and <= 40 && !clean.Contains(" - ") ? clean : app;
    }

    /// <summary>Reads the names from the system's process list, so no game has to be opened to ask.</summary>
    private static Dictionary<int, string> ProcessNames()
    {
        var names = new Dictionary<int, string>();
        foreach (var process in Process.GetProcesses())
            using (process)
                try { names[process.Id] = process.ProcessName; } catch (InvalidOperationException) { }
        return names;
    }

    private delegate bool WindowCallback(nint window, nint data);
    private delegate bool MonitorCallback(nint monitor, nint context, nint area, nint data);

    [StructLayout(LayoutKind.Sequential)] private struct Area { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Area Monitor, Work; public int Flags; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint context, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Area area);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
