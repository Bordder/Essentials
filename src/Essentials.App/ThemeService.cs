using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Essentials.App;

/// <summary>Applies the light or dark palette and colours the native title bar to match.</summary>
public sealed class ThemeService : IDisposable
{
    private readonly Application _app;
    private ThemeChoice _choice;
    private bool? _dark;

    public ThemeService(Application app, ThemeChoice choice)
    {
        _app = app;
        Apply(choice);
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    public void Apply(ThemeChoice choice)
    {
        _choice = choice;
        var dark = choice == ThemeChoice.Dark || (choice == ThemeChoice.System && WindowsUsesDark());
        if (dark == _dark) return;
        _dark = dark;
        _app.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Essentials;component/Themes/{(dark ? "Dark" : "Light")}.xaml"),
        };
        foreach (Window window in _app.Windows) StyleTitleBar(window);
    }

    /// <summary>Keeps the real title bar, so snap layouts and accessibility keep working.</summary>
    public void StyleTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var dark = _dark == true ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
        var back = (Color)_app.FindResource("BackColor");
        var caption = back.R | back.G << 8 | back.B << 16;
        _ = DwmSetWindowAttribute(handle, 35, ref caption, 4); // DWMWA_CAPTION_COLOR, ignored before Windows 11
    }

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General) _app.Dispatcher.BeginInvoke(() => Apply(_choice));
    }

    private static bool WindowsUsesDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) is 0;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
