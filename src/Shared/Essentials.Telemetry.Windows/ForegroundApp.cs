using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Essentials.Telemetry.Windows;

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom);

/// <summary>The program in front, found with window calls only. The program itself is never opened.</summary>
/// <param name="FillsScreen">Covers its whole monitor and is not the desktop.</param>
/// <param name="Monitor">The monitor it is on, in physical pixels.</param>
/// <param name="WorkArea">The same without the taskbar.</param>
public sealed record ForegroundApp(int ProcessId, bool FillsScreen, PixelRect Monitor, PixelRect WorkArea)
{
    public bool IsEssentials => ProcessId == Environment.ProcessId;

    public static ForegroundApp? Get()
    {
        var window = GetForegroundWindow();
        if (window == 0) return null;
        _ = GetWindowThreadProcessId(window, out var process);

        var type = new StringBuilder(64);
        _ = GetClassName(window, type, type.Capacity);
        if (type.ToString() == "ApplicationFrameWindow")
        {
            // Store games live in a frame that belongs to Windows. Their own window is inside it.
            var inner = FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null);
            if (inner != 0) _ = GetWindowThreadProcessId(inner, out process);
        }

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref info) || !GetWindowRect(window, out var bounds)) return null;
        var screen = info.Monitor;
        var fills = bounds.Left <= screen.Left && bounds.Top <= screen.Top && bounds.Right >= screen.Right && bounds.Bottom >= screen.Bottom
            && type.ToString() is not ("Progman" or "WorkerW");
        return new ForegroundApp(process, fills, screen, info.Work);
    }

    /// <summary>The Windows process that draws the desktop and puts every window on screen.</summary>
    public static int? DesktopProcessId()
    {
        using var self = Process.GetCurrentProcess();
        var found = Process.GetProcessesByName("dwm");
        try { return found.FirstOrDefault(p => p.SessionId == self.SessionId)?.Id; }
        finally { foreach (var process in found) process.Dispose(); }
    }

    /// <summary>The name in Task Manager, such as "eldenring".</summary>
    public string Name()
    {
        try
        {
            using var process = Process.GetProcessById(ProcessId);
            return process.ProcessName;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return "Unknown game"; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public PixelRect Monitor, Work;
        public int Flags;
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? type, string? title);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint fallback);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out PixelRect bounds);
}
