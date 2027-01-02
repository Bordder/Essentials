using System.Diagnostics;
using Essentials.Telemetry;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>Names of running programs from Windows' own list. The programs themselves are never opened.</summary>
internal static class ProcessNames
{
    public static string Of(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.ProcessName;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return ""; }
    }

    public static bool AntiCheatIsRunning()
    {
        var processes = Process.GetProcesses();
        try { return AntiCheat.Find(processes.Select(Name), forDriver: false) is not null; }
        finally { foreach (var process in processes) process.Dispose(); }

        static string Name(Process process)
        {
            try { return process.ProcessName; }
            catch (InvalidOperationException) { return ""; } // it just closed
        }
    }
}
