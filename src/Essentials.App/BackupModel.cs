using System.IO;
using System.Windows;
using Essentials.Core;
using Essentials.Core.Backup;
using Microsoft.Win32;

namespace Essentials.App;

/// <summary>The Backup part of the Settings page.</summary>
public sealed class BackupModel(BackupService service, Func<IReadOnlyList<ITool>> running, Action saveSettings, Func<bool> isUpdating, Action restart) : Observable
{
    private const string Filter = "Essentials backup (*.json)|*.json";

    public string Done { get; private set; } = "";
    public string Problem { get; private set; } = "";
    public bool HasDone => Done.Length > 0;
    public bool HasProblem => Problem.Length > 0;
    public bool CanUndo => service.Before is not null;

    public void AskAndSave(Window owner)
    {
        var dialog = new SaveFileDialog { Filter = Filter, FileName = $"Essentials settings {DateTime.Now:yyyy-MM-dd}.json", AddExtension = true };
        if (dialog.ShowDialog(owner) == true) Save(dialog.FileName);
    }

    public void Save(string path) => Try(() =>
    {
        saveSettings();
        var (backup, problems) = service.Collect(running());
        backup.Write(path);
        Say($"Saved to {path}", problems);
    });

    public void AskAndRestore(Window owner)
    {
        var dialog = new OpenFileDialog { Filter = Filter };
        if (dialog.ShowDialog(owner) == true)
            Restore(dialog.FileName, backup => Ask(owner,
                $"Restore the settings from {When(backup)}?\n\n" +
                "They replace the settings you have now, and Essentials restarts. You can undo it in Settings afterwards. " +
                "If the backup keeps clipboard history for a shorter time, older copies are deleted for good.\n\n" +
                "Only restore a file you saved yourself. A backup can contain shortcuts that start programs."));
    }

    public void AskAndUndo(Window owner)
    {
        if (service.Before is { } before)
            Restore(before, backup => Ask(owner, $"Go back to the settings you had before the restore, on {When(backup)}?\n\nEssentials restarts."));
    }

    public void Restore(string path, Func<SettingsBackup, bool> confirm) => Try(() =>
    {
        var chosen = service.Read(path);
        if (!confirm(chosen)) return;
        // Asked last, because a recording can start while the question is open.
        if (Work.Current is { } work) throw new BackupException($"{work}. Wait until that is done, then restore.");
        if (isUpdating()) throw new BackupException("Essentials is updating. Restore the backup after that.");
        saveSettings();
        var (now, problems) = service.Collect(running());
        if (problems.Count > 0) throw new BackupException(string.Join(' ', problems) + " Nothing was restored, because you couldn't undo it.");
        service.Queue(chosen, now);
        restart();
    });

    /// <summary>False when the app did not start with a restore.</summary>
    public bool Finish()
    {
        if (service.Finish(running()) is not var (backup, problems)) return false;
        Say(backup is null ? "" : $"Your settings from {When(backup)} are back.", problems);
        return true;
    }

    private static string When(SettingsBackup backup) => backup.Made.LocalDateTime.ToString("d MMMM yyyy, HH:mm");

    private static bool Ask(Window owner, string question) =>
        MessageBox.Show(owner, question, "Essentials", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    private void Try(Action action)
    {
        Say("", []);
        try { action(); }
        catch (BackupException error) { Say("", [error.Message]); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Say("", [$"That didn't work: {error.Message}"]); }
    }

    private void Say(string done, IReadOnlyList<string> problems)
    {
        (Done, Problem) = (done, string.Join(' ', problems));
        foreach (var name in (string[])[nameof(Done), nameof(HasDone), nameof(Problem), nameof(HasProblem), nameof(CanUndo)]) Raise(name);
    }
}
