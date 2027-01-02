namespace Essentials.Core.Backup;

/// <summary>
/// A restore happens while the app starts, before any tool reads its settings. Until then the chosen backup waits
/// here, next to a backup of the settings it replaces.
/// </summary>
public sealed class RestoreQueue(string dataRoot)
{
    private readonly string _next = Path.Combine(dataRoot, "restore", "next.json");
    private readonly string _before = Path.Combine(dataRoot, "restore", "before.json");

    /// <summary>The settings from before the last restore. Null when nothing was restored.</summary>
    public string? Before => File.Exists(_before) ? _before : null;

    public void Add(SettingsBackup chosen, SettingsBackup now)
    {
        // This order, because the chosen one can be the one in "before". Nothing counts until "next" exists.
        var waiting = _next + ".new";
        chosen.Write(waiting);
        now.Write(_before);
        File.Move(waiting, _next, overwrite: true);
    }

    /// <summary>Takes the waiting backup out, so a restore that fails is not tried again at every start.</summary>
    public SettingsBackup? Take(Updates.AppVersion current)
    {
        if (!File.Exists(_next)) return null;
        try { return SettingsBackup.Read(_next, current); }
        finally { File.Delete(_next); }
    }
}
