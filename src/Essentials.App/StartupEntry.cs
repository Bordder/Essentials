using System.IO;
using Microsoft.Win32;

namespace Essentials.App;

/// <summary>The "start with Windows" switch. It writes one value for the current user only.</summary>
public static class StartupEntry
{
    public const string TrayArgument = "--tray";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Essentials";

    private static string Command => $"\"{Environment.ProcessPath}\" {TrayArgument}";

    /// <summary>False when the entry points at an old copy, so turning it on again repairs it.</summary>
    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Points the entry at this copy after the app moved. A zip copy tried out beside another one leaves the
    /// entry alone while that other copy still exists.
    /// </summary>
    public static void Repair(bool isInstalled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (IsOn || key?.GetValue(ValueName) is not string old) return;
        var target = old.StartsWith('"') ? old.Split('"')[1] : old;
        if (isInstalled || !File.Exists(target)) Set(true);
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(ValueName, Command);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
