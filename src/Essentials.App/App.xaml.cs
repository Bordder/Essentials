using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Essentials.Core;
using Essentials.Core.Backup;

namespace Essentials.App;

public partial class App : Application
{
    // Explorer needs a moment to launch every selected file. Longer than this would feel slow for one file.
    private static readonly TimeSpan BatchQuietTime = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(20);

    // Pipe names are shared by everyone signed in to the PC, unlike the event above.
    private static readonly string PipeName = $"Essentials.Commands.{Process.GetCurrentProcess().SessionId}";

    private readonly CancellationTokenSource _stopListening = new();
    private readonly string _dataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Essentials");

    private EventWaitHandle _showRequest = null!;
    private RegisteredWaitHandle _showWait = null!;
    private IDisposable _quitRequest = null!;
    private AppLog _log = null!;
    private SettingsStore _store = null!;
    private AppSettings _settings = null!;
    private ThemeService _theme = null!;
    private HotkeyService _hotkeys = null!;
    private ToolHost _host = null!;
    private TrayIcon _tray = null!;
    private MainWindow _window = null!;
    private CommandBatcher _batcher = null!;
    private ExplorerMenuService _explorerMenu = null!;
    private Updates _updates = null!;
    private volatile bool _exiting;
    private volatile bool _reopen;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Maintenance.TryRun(e.Args, _dataRoot) is { } exitCode)
        {
            Shutdown(exitCode);
            return;
        }

        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Maintenance.InstanceName, out var first);
        var hasCommand = ToolCommand.TryParse(e.Args, out var command);
        if (!first)
        {
            if (!hasCommand) _showRequest.Set();
            else if (!CommandPipe.TrySend(PipeName, command!, SendTimeout, AllowForeground))
                MessageBox.Show("Essentials is not responding. Close it and try again.", "Essentials", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showRequest, (_, _) => OnShowRequest(), null, -1, false);
        _quitRequest = Maintenance.ListenForQuit(() => Dispatcher.BeginInvoke(ExitApp));

        Directory.CreateDirectory(_dataRoot);
        _log = new AppLog(Path.Combine(_dataRoot, "essentials.log"));
        DispatcherUnhandledException += (_, args) =>
        {
            _log.Write("app", "Unexpected error", args.Exception);
            MessageBox.Show($"Something went wrong: {args.Exception.Message}\n\nDetails are in {Path.Combine(_dataRoot, "essentials.log")}",
                "Essentials", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        var menu = new MenuModel(ToolLoader.LoadFrom(AppContext.BaseDirectory, (message, error) => _log.Write("app", message, error)));
        // Before anything reads its settings.
        var backup = new BackupService(_dataRoot, [.. menu.All.Select(entry => entry.Tool).OfType<ITool>()], _log);
        backup.ApplyWaiting();

        _store = new SettingsStore(Path.Combine(_dataRoot, "settings.json"));
        _settings = _store.Load<AppSettings>();
        _theme = new ThemeService(this, _settings.Theme);
        _hotkeys = new HotkeyService(_log);

        menu.Selected = menu.All.FirstOrDefault(entry => entry.Info.Id == _settings.LastTool);
        void RunCommand(ToolCommand c) => Dispatcher.BeginInvoke(() => { if (!_exiting) _host.Run(c, menu.All); });
        _explorerMenu = new ExplorerMenuService(RunCommand, _log);
        _host = new ToolHost(_dataRoot, _hotkeys, _explorerMenu, _log, OpenPage);
        _updates = new Updates(_dataRoot, () => !_window.IsVisible, _settings, _log);
        _tray = new TrayIcon(ShowWindow, () => { ShowWindow(); _window.ShowUpdates(); }, ExitApp, _updates.Model);
        _window = new MainWindow(menu, new SettingsModel(_settings, SaveSettings, _theme, _updates), _settings, _log,
            new BackupModel(backup, () => _host.Running, SaveSettings, () => _updates.Model.IsWorking, Restart));
        _window.SourceInitialized += (_, _) => _theme.StyleTitleBar(_window);
        _window.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            if (_settings.KeepRunningInTray) { SaveSettings(); _window.Hide(); }
            else Dispatcher.BeginInvoke(ExitApp);
        };

        // Tools start last, so one that opens its page right away finds a window to open it in.
        _host.StartAll(menu.All);
        var restored = _window.FinishRestore();
        _batcher = new CommandBatcher(BatchQuietTime, RunCommand);
        _explorerMenu.Start();
        StartupEntry.Repair(_updates.IsInstalled);
        _updates.Start();
        _ = CommandPipe.ListenAsync(PipeName, _batcher.Add, (message, error) => _log.Write("app", message, error), _stopListening.Token);
        if (hasCommand) _batcher.Add(command!);
        else if (e.Args.Contains(ToolCommand.ToolArgument)) _log.Write("app", "The command line was not understood");

        var startInTray = hasCommand || e.Args.Contains(StartupEntry.TrayArgument);
        _tray.Visible = startInTray || _settings.KeepRunningInTray;
        if (!startInTray || restored) ShowWindow();
    }

    /// <summary>Runs on a background thread, because the UI thread is busy while the app closes.</summary>
    private void OnShowRequest()
    {
        // Opened again while closing: that launch was already turned away, so start a new one at the end.
        if (_exiting) _reopen = true;
        else Dispatcher.BeginInvoke(ShowWindow);
    }

    private void ShowWindow()
    {
        if (_exiting || _window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void OpenPage(ToolEntry entry)
    {
        ShowWindow();
        _window.OpenTool(entry);
    }

    /// <summary>Windows lets only the launched process take the front, so it passes that right on.</summary>
    private static void AllowForeground(System.IO.Pipes.NamedPipeClientStream pipe)
    {
        if (GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var process)) AllowSetForegroundWindow(process);
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(nint pipe, out uint process);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint process);

    private void SaveSettings()
    {
        _window.StoreState();
        _tray.Visible = _tray.Visible && !_window.IsVisible || _settings.KeepRunningInTray;
        try { _store.Save(_settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Write("app", "Could not save settings", error);
        }
    }

    private void Restart()
    {
        _reopen = true;
        ExitApp();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _stopListening.Cancel();
        _updates.Dispose();
        _explorerMenu.Dispose();
        _batcher.Dispose();
        SaveSettings();
        _window.Hide(); // tools may need a moment to stop, and a dead window looks like a crash
        _host.StopAll();
        _window.Close();
        _tray.Dispose();
        _hotkeys.Dispose();
        _theme.Dispose();
        _quitRequest.Dispose();
        _showWait.Unregister(null); // it keeps the handle, and so the name, alive
        _reopen |= _showRequest.WaitOne(0);
        _showRequest.Dispose(); // from here on, a new launch is the first one again
        if (_reopen) Process.Start(Environment.ProcessPath!)?.Dispose();
        Shutdown();
    }
}
