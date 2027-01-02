using System.Windows;
using System.Windows.Controls;

namespace Essentials.Tools.Benchmark;

/// <summary>Two ways to measure a game: a short test of one scene, and everything played from start to quit.</summary>
public partial class BenchmarkPage : UserControl
{
    private readonly BenchmarkTool _tool;
    private readonly BenchmarkView _runs;
    private readonly SessionsView _sessions;

    public BenchmarkPage(BenchmarkTool tool)
    {
        _tool = tool;
        _runs = new BenchmarkView(tool);
        _sessions = new SessionsView(tool);
        InitializeComponent();
        RunsTab.IsChecked = true;
        Loaded += (_, _) => { tool.SessionWanted += ShowWanted; ShowWanted(); };
        Unloaded += (_, _) => tool.SessionWanted -= ShowWanted;
    }

    private void OnTab(object sender, RoutedEventArgs e) => Body.Content = SessionsTab.IsChecked == true ? _sessions : _runs;

    private void ShowWanted()
    {
        if (_tool.Wanted is not { } session) return;
        _tool.Wanted = null;
        SessionsTab.IsChecked = true;
        _sessions.Open(session);
    }
}
