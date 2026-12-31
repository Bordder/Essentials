namespace Essentials.Tools.VolumeMixer;

public sealed class MixerSettings
{
    // Not letters: Ctrl+Alt is AltGr on many keyboards, where Ctrl+Alt+O would stop someone typing ó.
    public string NextDevice { get; set; } = "Ctrl+Alt+Home";
    public string AppUp { get; set; } = "Ctrl+Alt+PageUp";
    public string AppDown { get; set; } = "Ctrl+Alt+PageDown";
    public string AppMute { get; set; } = "Ctrl+Alt+End";

    /// <summary>Devices the switch shortcut passes over. Stored this way so a new device joins by itself.</summary>
    public List<string> SkippedDevices { get; set; } = [];

    public bool ShowMessages { get; set; } = true;
}
