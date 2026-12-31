using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Essentials.Core.Updates;

namespace Essentials.App;

/// <summary>Connects the update button to GitHub and to the setup file, and looks for a new version once a day.</summary>
public sealed class Updates : IDisposable
{
    // The first look waits until the app has finished starting.
    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(10), Interval = TimeSpan.FromHours(24);

    private readonly AppSettings _settings;
    private readonly GitHubUpdates _source;
    private readonly SetupRunner _setup;
    private readonly DispatcherTimer _timer = new();
    private readonly DispatcherTimer _cleanUp = new() { Interval = TimeSpan.FromMinutes(1) };

    public Updates(string dataRoot, Func<bool> isInTray, AppSettings settings, AppLog log)
    {
        _settings = settings;
        var text = typeof(Updates).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!AppVersion.TryParse(text, out var current)) throw new InvalidOperationException($"\"{text}\" is not a version number.");

        _source = new GitHubUpdates(current, Path.Combine(dataRoot, "updates"));
        _setup = new SetupRunner(isInTray);
        Model = new UpdateModel(current, _source, _setup, OpenPage, (message, error) => log.Write("updates", message, error));
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = Interval;
            await Model.Check(quiet: true);
        };
        // The setup that opened this version is still running at first, so its file can't be deleted yet.
        _cleanUp.Tick += (_, _) =>
        {
            _cleanUp.Stop();
            if (!Model.NeedsDownload) _source.Clear();
        };
        _cleanUp.Start();
    }

    public UpdateModel Model { get; }
    public bool IsInstalled => _setup.IsInstalled;

    /// <summary>Follows the setting. Call it again when that changes.</summary>
    public void Start()
    {
        _timer.Stop();
        if (!_settings.CheckForUpdates) return;
        _timer.Interval = FirstCheck;
        _timer.Start();
    }

    private static void OpenPage(Uri page) => Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();

    public void Dispose()
    {
        _timer.Stop();
        _cleanUp.Stop();
        _source.Dispose();
    }
}
