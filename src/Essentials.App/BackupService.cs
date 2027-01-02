using System.IO;
using System.Reflection;
using Essentials.Core;
using Essentials.Core.Backup;
using Essentials.Core.Updates;

namespace Essentials.App;

/// <summary>Makes backups of this PC's settings, and puts a waiting one in place while the app starts.</summary>
public sealed class BackupService(string dataRoot, IReadOnlyList<ITool> tools, AppLog log)
{
    private readonly RestoreQueue _queue = new(dataRoot);
    private readonly UserFolders _folders = UserFolders.OfThisPc();
    private readonly AppVersion _version = AppVersion.TryParse(
        typeof(BackupService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion, out var version)
        ? version : throw new InvalidOperationException("The app has no version number.");

    private SettingsBackup? _applied;
    private string? _failed;

    public string? Before => _queue.Before;

    public SettingsBackup Read(string path) => SettingsBackup.Read(path, _version);

    public (SettingsBackup Backup, IReadOnlyList<string> Problems) Collect(IReadOnlyList<ITool> running)
    {
        var problems = new List<string>();
        var backup = SettingsBackup.Collect(dataRoot, tools, running.ToHashSet(), _version.Text, StartupEntry.IsOn, _folders, (tool, error) =>
        {
            log.Write(tool.Id, "Could not back up everything", error);
            problems.Add($"Part of {SettingsBackup.NameOf(tool)} couldn't be read, so it isn't in the backup.");
        });
        return (backup, problems);
    }

    public void Queue(SettingsBackup chosen, SettingsBackup now) => _queue.Add(chosen, now);

    /// <summary>Call before any settings are loaded.</summary>
    public void ApplyWaiting()
    {
        try
        {
            if (_queue.Take(_version) is not { } backup) return;
            backup.Apply(dataRoot, tools, _folders);
            _applied = backup;
        }
        catch (Exception error) when (error is BackupException or IOException or UnauthorizedAccessException)
        {
            log.Write("backup", "Could not restore the settings", error);
            _failed = $"The restore stopped partway: {error.Message}";
        }
    }

    /// <summary>Call once the tools run. Null when nothing was restored.</summary>
    public (SettingsBackup? Backup, IReadOnlyList<string> Problems)? Finish(IReadOnlyList<ITool> running)
    {
        if (_failed is not null) return (null, [_failed]);
        if (_applied is not { } backup) return null;
        var problems = backup.RestoreOutside(running, _folders, (tool, error) => log.Write(tool.Id, "Could not restore everything", error)).ToList();
        try { if (StartupEntry.IsOn != backup.StartWithWindows) StartupEntry.Set(backup.StartWithWindows); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log.Write("backup", "Could not change Start with Windows", error);
            problems.Add("Windows didn't allow Start with Windows to be changed.");
        }
        return (backup, problems);
    }
}
