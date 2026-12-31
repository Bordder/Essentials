using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Essentials.Tools.Taskbar;

/// <summary>
/// Restarts the taskbar with Restart Manager, the documented way that installers use. It asks Explorer to close and
/// never forces it, so unsaved work in an Explorer window is not thrown away.
/// </summary>
public static class ShellRestarter
{
    /// <summary>Returns null when the taskbar came back, otherwise a sentence for the person. Takes a few seconds.</summary>
    public static string? Restart()
    {
        if (GetWindowThreadProcessId(GetShellWindow(), out var id) == 0) return StartIfMissing();

        using (var explorer = Process.GetProcessById((int)id))
        {
            var process = new UniqueProcess { Id = (int)id };
            var started = explorer.StartTime.ToFileTimeUtc();
            process.StartLow = (int)started;
            process.StartHigh = (int)(started >> 32);

            if (RmStartSession(out var session, 0, new System.Text.StringBuilder(33)) != 0) return "Windows would not start the restart.";
            try
            {
                if (RmRegisterResources(session, 0, null, 1, [process], 0, null) != 0 || RmShutdown(session, 0, 0) != 0)
                    return StartIfMissing() ?? "Explorer would not close. Close any File Explorer windows and try again, or sign out and in.";
                _ = RmRestart(session, 0, 0);
            }
            finally { _ = RmEndSession(session); }
        }
        RestartStartMenu();
        return StartIfMissing();
    }

    /// <summary>The Start menu runs on its own. Windows starts it again by itself.</summary>
    private static void RestartStartMenu()
    {
        var mine = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcessesByName("StartMenuExperienceHost"))
        {
            using (process)
            {
                try { if (process.SessionId == mine) process.Kill(); }
                catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }
    }

    private static string? StartIfMissing()
    {
        if (WaitForTaskbar(8)) return null;
        Process.Start(new ProcessStartInfo(System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = true })?.Dispose();
        return WaitForTaskbar(8) ? null : "The taskbar has not come back. Press Ctrl+Shift+Esc, choose Run new task and type explorer.";
    }

    private static bool WaitForTaskbar(int seconds)
    {
        for (var tries = seconds * 4; tries > 0; tries--)
        {
            if (FindWindow("Shell_TrayWnd", null) != 0) return true;
            Thread.Sleep(250);
        }
        return false;
    }

    /// <summary>RM_UNIQUE_PROCESS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess { public int Id, StartLow, StartHigh; }

    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string className, string? title);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint session, int flags, System.Text.StringBuilder key);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint session);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint files, string[]? fileNames, uint processes, UniqueProcess[] list, uint services, string[]? serviceNames);
    [DllImport("rstrtmgr.dll")] private static extern int RmShutdown(uint session, uint flags, nint progress);
    [DllImport("rstrtmgr.dll")] private static extern int RmRestart(uint session, int flags, nint progress);
}
