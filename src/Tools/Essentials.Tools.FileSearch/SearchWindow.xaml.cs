using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Essentials.Tools.FileSearch;

/// <summary>The search on its own, opened with the shortcut. It hides instead of closing, so it comes back at once.</summary>
public partial class SearchWindow : Window
{
    private readonly FileSearchTool _tool;
    private FileSearchView? _view;
    private bool _closing;

    public SearchWindow(FileSearchTool tool)
    {
        _tool = tool;
        InitializeComponent();
        Closing += (_, e) =>
        {
            if (_closing) return;
            e.Cancel = true;
            Hide();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) { Host.Content = null; _view = null; } };
    }

    public void ShowInFront()
    {
        if (_view is null) Host.Content = _view = new FileSearchView(_tool) { Done = Hide };
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        MatchTitleBar();
        Activate();
        _view.FocusSearch();
    }

    public void CloseForGood()
    {
        _closing = true;
        Close();
    }

    /// <summary>A dark title bar with the dark theme. Windows leaves it light otherwise.</summary>
    private void MatchTitleBar()
    {
        const int useDarkMode = 20;
        var dark = TryFindResource("BackBrush") is SolidColorBrush { Color: var c } && c.R + c.G + c.B < 384 ? 1 : 0;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, useDarkMode, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
