namespace Essentials.Tools.WindowManager.Logic;

public sealed record WindowFacts(string Title, string Class, bool Visible, bool Cloaked, bool Owned, bool ToolWindow, bool AppWindow, bool NoActivate);

public static class WindowFilter
{
    private static readonly HashSet<string> Shell =
        ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"];

    /// <summary>Whether a person would call this a window: roughly what has a taskbar button.</summary>
    public static bool Shows(WindowFacts window) =>
        window.Visible && !window.Cloaked && !string.IsNullOrWhiteSpace(window.Title) && !Shell.Contains(window.Class)
        && (window.AppWindow || !(window.Owned || window.ToolWindow || window.NoActivate));
}
