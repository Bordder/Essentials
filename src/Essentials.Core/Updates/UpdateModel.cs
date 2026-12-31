namespace Essentials.Core.Updates;

public interface ISetupRunner
{
    /// <summary>Whether this copy was put here by the setup. A copy from the zip was not.</summary>
    bool IsInstalled { get; }

    /// <summary>
    /// Checks the file once more and starts it. Setup closes the app when it is ready, so the task only
    /// finishes when setup ended without doing that. Returns its exit code.
    /// </summary>
    Task<int> Run(string path, SetupFile setup);
}

public enum UpdateStep { Unknown, Checking, UpToDate, Available, Downloading, Installing }

/// <summary>What the update button and the Updates part of the settings show. Use it on the UI thread.</summary>
public sealed class UpdateModel(AppVersion current, IUpdateSource source, ISetupRunner setup, Action<Uri> openPage, Action<string, Exception?> log) : Observable
{
    private CancellationTokenSource? _cancel;
    private Release? _release;
    private string? _downloaded;
    private string? _problem;

    public UpdateStep Step { get; private set; }
    public double Progress { get; private set; }
    public string Current => $"You have version {current}.";

    public bool HasUpdate => _release is not null;
    public bool IsWorking => Step is UpdateStep.Checking or UpdateStep.Downloading or UpdateStep.Installing;
    /// <summary>The downloaded file is in use, or will be when the button is pressed again.</summary>
    public bool NeedsDownload => IsWorking || _downloaded is not null;
    public bool IsDownloading => Step == UpdateStep.Downloading;
    public bool HasProblem => _problem is not null;
    public string? Problem => _problem;

    /// <summary>The setup file can be missing, or be refused by Windows, and then the page is the way on.</summary>
    private bool ByHand => _release is { Setup: null };

    /// <summary>For the button under the menu.</summary>
    public string MenuText => Step switch
    {
        UpdateStep.Downloading => $"Downloading {Progress:0%}",
        UpdateStep.Installing => "Installing",
        _ => $"Update to {_release?.Version}",
    };

    /// <summary>For the button in the settings.</summary>
    public string ButtonText => Step switch
    {
        UpdateStep.Checking => "Checking",
        UpdateStep.Downloading => "Cancel",
        UpdateStep.Installing => "Installing",
        _ when _release is null => "Check for updates",
        _ when ByHand => "Open download page",
        _ => $"Update to {_release.Version}",
    };

    public bool CanPress => Step is not (UpdateStep.Checking or UpdateStep.Installing);

    public string Status => Step switch
    {
        UpdateStep.Checking => "Looking for a new version.",
        UpdateStep.UpToDate => "That is the newest one.",
        UpdateStep.Downloading => $"Downloading {_release!.Version}: {Progress:0%} of {_release.Setup!.Size / 1_000_000.0:0} MB. You can keep using Essentials.",
        UpdateStep.Installing when setup.IsInstalled => "Setup is running. Essentials closes and opens again by itself.",
        UpdateStep.Installing => "Follow the steps in the setup window. It closes this copy when it's ready.",
        UpdateStep.Available when ByHand => $"Version {_release!.Version} is out, but it has to be downloaded by hand.",
        UpdateStep.Available when setup.IsInstalled => $"Version {_release!.Version} is out. Essentials closes for a moment while it installs. Your settings stay.",
        UpdateStep.Available => $"Version {_release!.Version} is out. You're running Essentials from an unzipped folder. This opens a setup that installs it properly. Your settings stay, and you can delete the old folder afterwards.",
        _ => "",
    };

    /// <summary>A check that runs by itself stays silent about problems, because being offline is normal.</summary>
    public async Task Check(bool quiet = false)
    {
        if (IsWorking) return;
        var before = Step;
        Show(UpdateStep.Checking);
        try
        {
            var found = await source.FindNewer(CancellationToken.None);
            if (found != _release) _downloaded = null;
            _release = found;
            Show(found is null ? UpdateStep.UpToDate : UpdateStep.Available);
        }
        catch (Exception error)
        {
            log("Could not check for updates", error);
            Show(before, quiet ? null : Explain(error));
        }
    }

    /// <summary>The one button: checks, updates, cancels or opens the page, whichever fits now.</summary>
    public async Task Press()
    {
        if (IsDownloading) _cancel?.Cancel();
        else if (!CanPress) return;
        else if (_release is null) await Check();
        else if (_release.Setup is null) openPage(_release.Page);
        else await Update(_release.Setup);
    }

    public void OpenPage()
    {
        if (_release is not null) openPage(_release.Page);
    }

    private async Task Update(SetupFile file)
    {
        if (IsBusy()) return;
        try
        {
            if (_downloaded is null)
            {
                using var cancel = _cancel = new CancellationTokenSource();
                Progress = 0;
                Show(UpdateStep.Downloading);
                try { _downloaded = await source.Download(file, new Progress<double>(ShowProgress), cancel.Token); }
                finally { _cancel = null; }
                // Something may have been started during the download.
                if (IsBusy()) return;
            }
            Show(UpdateStep.Installing);
            var code = await setup.Run(_downloaded, file);
            log($"Setup ended with code {code} and the app is still open", null);
            Show(UpdateStep.Available, code == 0 ? null : setup.IsInstalled
                ? "The update didn't install, so you still have your old version. The setup log is in the data folder."
                : "Setup closed before it finished. Nothing was changed.");
        }
        catch (OperationCanceledException) { Show(UpdateStep.Available); }
        catch (Exception error)
        {
            _downloaded = null;
            log("Could not update", error);
            Show(UpdateStep.Available, Explain(error));
        }
    }

    private bool IsBusy()
    {
        if (Work.Current is not { } what) return false;
        Show(UpdateStep.Available, $"{what}. Updating would cut that off, so press Update again when it's done.");
        return true;
    }

    private void ShowProgress(double value)
    {
        // Reports are posted, so the last ones can arrive after the download has ended.
        if (!IsDownloading) return;
        Progress = value;
        RaiseAll();
    }

    private void Show(UpdateStep step, string? problem = null)
    {
        (Step, _problem) = (step, problem);
        RaiseAll();
    }

    private void RaiseAll() => Raise("");

    private static string Explain(Exception error) => error is UpdateException ? error.Message : $"Something went wrong: {error.Message}";
}
