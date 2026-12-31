using System.IO;
using Essentials.Core;

namespace Essentials.App;

/// <summary>
/// What the setup file asks Essentials.exe to do. Neither command opens the app:
/// <c>--quit</c> asks a running copy to close and waits for it, <c>--remove-traces</c> undoes what the app
/// changed in Windows, for the uninstaller.
/// </summary>
public static class Maintenance
{
    public const string InstanceName = "Essentials.SingleInstance";
    private const string QuitName = "Essentials.Quit";

    // installer/essentials.nsi knows these numbers.
    private const int Done = 0, CannotAsk = 10, StillOpen = 11;

    private static readonly TimeSpan CloseTime = TimeSpan.FromSeconds(30);

    /// <summary>The exit code, or null when this is a normal start.</summary>
    public static int? TryRun(string[] args, string dataRoot) => args switch
    {
        ["--quit"] => Quit(),
        ["--remove-traces"] => RemoveTraces(dataRoot),
        _ => null,
    };

    /// <summary>Calls <paramref name="quit"/> on a background thread when setup wants the app closed.</summary>
    public static IDisposable ListenForQuit(Action quit)
    {
        var request = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName);
        var wait = ThreadPool.RegisterWaitForSingleObject(request, (_, _) => quit(), null, -1, false);
        return new Listener(request, wait);
    }

    private static int Quit()
    {
        try
        {
            EventWaitHandle? request;
            for (var tries = 0; !EventWaitHandle.TryOpenExisting(QuitName, out request); tries++)
            {
                if (!IsOpen()) return Done;
                if (tries == 20) return CannotAsk; // beta 3 and older do not listen
                Thread.Sleep(100); // it may be starting or closing right now
            }
            using (request) request.Set();
            for (var end = Environment.TickCount64 + (long)CloseTime.TotalMilliseconds; Environment.TickCount64 < end; Thread.Sleep(100))
                if (!IsOpen()) return Done;
            return StillOpen;
        }
        catch (UnauthorizedAccessException) { return CannotAsk; } // it runs as administrator
    }

    private static bool IsOpen()
    {
        if (!EventWaitHandle.TryOpenExisting(InstanceName, out var app)) return false;
        app.Dispose();
        return true;
    }

    private static int RemoveTraces(string dataRoot)
    {
        Directory.CreateDirectory(dataRoot);
        var log = new AppLog(Path.Combine(dataRoot, "essentials.log"));
        var failed = false;

        Try("start with Windows", () => { if (StartupEntry.IsOn) StartupEntry.Set(false); });
        Try("right-click entries", ExplorerMenuService.RemoveAll);
        Try("desktop shortcut", DesktopShortcut.Remove);
        foreach (var tool in ToolLoader.LoadFrom(AppContext.BaseDirectory, (message, error) => log.Write("uninstall", message, error)))
            if (tool is ICleanUp cleaner)
                Try(tool.Id, () => cleaner.CleanUp(
                    new SettingsStore(ToolHost.SettingsFile(dataRoot, tool.Id)), message => log.Write(tool.Id, message)));
        return failed ? 1 : Done;

        void Try(string what, Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                failed = true;
                log.Write("uninstall", $"Could not remove: {what}", error);
            }
        }
    }

    private sealed class Listener(EventWaitHandle request, RegisteredWaitHandle wait) : IDisposable
    {
        public void Dispose()
        {
            wait.Unregister(null);
            request.Dispose();
        }
    }
}
