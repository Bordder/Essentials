using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Essentials.Tools.Taskbar;

/// <summary>The real values: the current user's registry, and Windows' own call for auto-hide.</summary>
public sealed class WindowsSettings(TaskbarFader fader) : IWindowsSettings
{
    private const string ColoursPath = "Themes\\Personalize";

    /// <summary>The last announcement, for a caller that is about to exit.</summary>
    public Task Announced { get; private set; } = Task.CompletedTask;

    public static WindowsVersion ReadVersion() => new(
        Environment.OSVersion.Version.Build,
        Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", 0) as int? ?? 0);

    public int? Read(SettingKey key)
    {
        if (key == SettingKey.AutoHide) return ReadAutoHide() ? 1 : 0;
        using var folder = Registry.CurrentUser.OpenSubKey(key.Path);
        return folder?.GetValue(key.Name) switch
        {
            null => null,
            int number => number,
            _ => throw new InvalidDataException($"{key.Name} is not a DWORD"),
        };
    }

    public void Write(SettingKey key, int? value)
    {
        if (key == SettingKey.AutoHide)
        {
            WriteAutoHide(value == 1);
            return;
        }
        if (value is { } number)
        {
            using var folder = Registry.CurrentUser.CreateSubKey(key.Path);
            folder.SetValue(key.Name, number, RegistryValueKind.DWord);
        }
        else
        {
            using var folder = Registry.CurrentUser.OpenSubKey(key.Path, writable: true);
            folder?.DeleteValue(key.Name, throwOnMissingValue: false);
        }
    }

    public void Announce(IReadOnlyCollection<SettingKey> changed)
    {
        if (changed.Contains(SettingKey.Fade)) fader.Apply(FadeLevel());

        var areas = changed.Where(k => k != SettingKey.AutoHide && k != SettingKey.Fade)
            .Select(k => k.Path.EndsWith(ColoursPath, StringComparison.Ordinal) ? "ImmersiveColorSet" : "TraySettings")
            .Distinct().ToArray();
        // Off the UI thread, because a hung window anywhere on the PC would hold this up.
        if (areas.Length > 0)
            Announced = Task.Run(() => { foreach (var area in areas) SendMessageTimeout(0xFFFF, 0x001A, 0, area, 2, 500, out _); }); // WM_SETTINGCHANGE to all windows
    }

    public int FadeLevel()
    {
        try { return Read(SettingKey.Fade) ?? 100; }
        catch (InvalidDataException) { return 100; }
    }

    // ---- Auto-hide ----

    private const uint GetState = 4, SetState = 10; // ABM_GETSTATE, ABM_SETSTATE
    private const int AutoHideFlag = 1;

    private static bool ReadAutoHide()
    {
        var data = NewData();
        return ((int)SHAppBarMessage(GetState, ref data) & AutoHideFlag) != 0;
    }

    private static void WriteAutoHide(bool on)
    {
        var data = NewData();
        var state = (int)SHAppBarMessage(GetState, ref data);
        data.Param = on ? state | AutoHideFlag : state & ~AutoHideFlag;
        SHAppBarMessage(SetState, ref data);
    }

    private static AppBarData NewData() => new() { Size = Marshal.SizeOf<AppBarData>(), Window = FindWindow("Shell_TrayWnd", null) };

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public nint Window;
        public uint Callback, Edge;
        public int Left, Top, Right, Bottom;
        public nint Param;
    }

    [DllImport("shell32.dll")]
    private static extern nint SHAppBarMessage(uint message, ref AppBarData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wide, string text, uint flags, uint wait, out nint result);
}
