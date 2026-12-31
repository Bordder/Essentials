namespace Essentials.App;

public enum ThemeChoice { System, Dark, Light }

public sealed class AppSettings
{
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    public bool KeepRunningInTray { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public string? LastTool { get; set; }
    public double Width { get; set; } = 1120;
    public double Height { get; set; } = 740;
    public bool Maximized { get; set; }
}
