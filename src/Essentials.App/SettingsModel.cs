using Essentials.Core;

namespace Essentials.App;

/// <summary>Every change applies and saves at once, so there is no Save button.</summary>
public sealed class SettingsModel(AppSettings settings, Action save, ThemeService theme, Updates updates) : Observable
{
    public Core.Updates.UpdateModel Update => updates.Model;

    public IReadOnlyList<ThemeChoice> Themes { get; } = Enum.GetValues<ThemeChoice>();

    public ThemeChoice Theme
    {
        get => settings.Theme;
        set
        {
            settings.Theme = value;
            theme.Apply(value);
            save();
            Raise();
        }
    }

    public bool KeepRunningInTray
    {
        get => settings.KeepRunningInTray;
        set { settings.KeepRunningInTray = value; save(); Raise(); }
    }

    public bool CheckForUpdates
    {
        get => settings.CheckForUpdates;
        set { settings.CheckForUpdates = value; save(); updates.Start(); Raise(); }
    }

    public bool StartWithWindows
    {
        get => StartupEntry.IsOn;
        set { StartupEntry.Set(value); Raise(); }
    }
}
