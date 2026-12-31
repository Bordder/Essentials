using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Essentials.Tools.AppLauncher;

/// <summary>Opens items the way Explorer does.</summary>
internal static class Opener
{
    private const int CancelledByPerson = 1223;

    /// <summary>Returns what went wrong, in words, or null. Saying no to the administrator prompt is not a problem.</summary>
    public static string? Open(LaunchItem item, bool asAdmin)
    {
        try
        {
            if (item.Kind == ItemKind.Command) Run(item.Target);
            else Start(item, asAdmin);
            return null;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == CancelledByPerson) { return null; }
        // The full message repeats the path and working folder. Windows' own text for the code is enough.
        catch (Win32Exception error) { return new Win32Exception(error.NativeErrorCode).Message; }
        catch (Exception error) when (error is IOException or InvalidOperationException) { return error.Message; }
    }

    public static string? ShowLocation(string path)
    {
        if (!Path.Exists(path)) return "The file is no longer there.";
        try
        {
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(explorer, Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"")?.Dispose();
            return null;
        }
        catch (Win32Exception error) { return error.Message; }
    }

    private static void Start(LaunchItem item, bool asAdmin)
    {
        var target = Environment.ExpandEnvironmentVariables(item.Target);
        var start = new ProcessStartInfo(target, item.Arguments)
        {
            UseShellExecute = true,
            Verb = asAdmin ? "runas" : "",
            // Many older programs look for their files in the folder they start in.
            WorkingDirectory = target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target)
                ? Path.GetDirectoryName(target)! : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        Process.Start(start)?.Dispose();
    }

    private static void Run(string command)
    {
        var done = command switch
        {
            "lock" => LockWorkStation(),
            "sleep" => SetSuspendState(false, false, false),
            // Without /f, and with no delay, Windows still lets apps ask about unsaved work.
            "restart" => ShutDown("/r /t 0"),
            "shutdown" => ShutDown("/s /t 0"),
            "signout" => ShutDown("/l"),
            _ => throw new InvalidOperationException($"Unknown command {command}"),
        };
        if (!done) throw new Win32Exception();
    }

    private static bool ShutDown(string arguments)
    {
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments) { CreateNoWindow = true })?.Dispose();
        return true;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll", SetLastError = true)] private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
}
