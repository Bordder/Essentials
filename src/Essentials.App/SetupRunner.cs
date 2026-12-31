using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Essentials.Core.Updates;
using Microsoft.Win32;

namespace Essentials.App;

/// <summary>
/// Starts the setup of a new version. Setup unpacks beside this version, asks this app to close, swaps
/// the two and opens the new one. If that fails it puts this version back.
/// </summary>
public sealed class SetupRunner(Func<bool> isInTray) : ISetupRunner
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Essentials";
    private const int BlockedByAppControl = 4551, BlockedByPolicy = 1260, LooksLikeVirus = 225, Refused = 5;

    public bool IsInstalled { get; } = FindInstalled();

    private static bool FindInstalled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        if (key?.GetValue("InstallLocation") is not string { Length: > 0 } location) return false;
        try { return Same(Path.Combine(location.Trim('"'), "app"), AppContext.BaseDirectory); }
        catch (ArgumentException) { return false; }
    }

    private static bool Same(string a, string b) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    public async Task<int> Run(string path, SetupFile setup)
    {
        using var process = await Task.Run(() => CheckAndStart(path, setup, isInTray()));
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private Process CheckAndStart(string path, SetupFile setup, bool inTray)
    {
        // Held open until setup runs, so that the file that was checked is the file that starts.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!GitHubUpdates.Matches(SHA256.HashData(file), setup))
            throw new UpdateException("The downloaded update was changed on this PC, so it wasn't started. Try again.");

        // The folder a program runs in can't be renamed, so setup must not run in the app's own.
        var start = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)! };
        if (IsInstalled)
        {
            start.ArgumentList.Add("/UPDATE");
            if (inTray) start.ArgumentList.Add("/TRAY");
        }
        try { return Process.Start(start)!; }
        catch (Win32Exception error)
        {
            throw new UpdateException(error.NativeErrorCode switch
            {
                BlockedByAppControl => "Windows blocked the update. Smart App Control does that because Essentials isn't signed yet. You still have your old version.",
                BlockedByPolicy or LooksLikeVirus or Refused => $"Windows blocked the update: {error.Message} You still have your old version.",
                _ => $"The update couldn't start: {error.Message} You still have your old version.",
            }, error);
        }
    }
}
