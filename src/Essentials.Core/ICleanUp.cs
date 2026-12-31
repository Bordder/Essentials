namespace Essentials.Core;

/// <summary>Implement this beside <see cref="ITool"/> when the tool changes Windows itself.</summary>
public interface ICleanUp
{
    /// <summary>
    /// Called by the uninstaller on a tool that was never started. Put back what the tool changed in Windows,
    /// and return only when that is done. Right-click entries and the tool's own files are not your job.
    /// </summary>
    void CleanUp(SettingsStore settings, Action<string> log);
}
