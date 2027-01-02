namespace Essentials.Core;

/// <summary>
/// The contract every tool implements. One project under src/Tools holds one tool.
/// All members are called on the UI thread.
/// </summary>
public interface ITool
{
    /// <summary>Must match the id of an entry in <see cref="ToolCatalog"/>.</summary>
    string Id { get; }

    /// <summary>
    /// Called once when the app launches, before any window of the tool exists.
    /// Register hotkeys and start background work here. Keep it fast: it delays app start.
    /// </summary>
    void Start(IToolContext context);

    /// <summary>
    /// Creates the tool's page, a WPF FrameworkElement. Called when the person opens the tool,
    /// and again if they close and reopen it.
    /// </summary>
    object CreateView();

    /// <summary>Called once when the app exits. Hotkeys are released by the app.</summary>
    void Stop();
}

/// <summary>What the app gives to each tool.</summary>
public interface IToolContext
{
    /// <summary>A folder that belongs to this tool alone. It exists already.</summary>
    string DataFolder { get; }

    SettingsStore Settings { get; }

    IHotkeys Hotkeys { get; }

    void Log(string message, Exception? error = null);

    /// <summary>Brings the app to the front with this tool open. Call it on the UI thread.</summary>
    void OpenPage() { }

    /// <summary>This tool's right-click entries in Explorer. Clicks arrive through <see cref="IToolCommands"/>.</summary>
    IExplorerMenu ExplorerMenu => throw new NotSupportedException();

    /// <summary>Another tool that can do this, such as <see cref="IOverlayForGames"/>, or null when it isn't running. Not yet known in Start.</summary>
    T? Find<T>() where T : class => null;
}

public interface IHotkeys
{
    /// <summary>
    /// Registers a system-wide shortcut. Returns null when Windows, another app or another
    /// tool already uses it, so the tool can say so. Dispose the result to release it.
    /// </summary>
    IDisposable? TryRegister(Hotkey hotkey, Action pressed);
}
