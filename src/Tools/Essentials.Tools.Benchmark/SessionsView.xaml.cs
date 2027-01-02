using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.Benchmark;

/// <summary>Every game played, with the ticked sessions side by side.</summary>
public partial class SessionsView : UserControl
{
    private readonly BenchmarkTool _tool;
    private bool _filling;
    private GameSession? _labelled;

    public SessionsView(BenchmarkTool tool)
    {
        _tool = tool;
        InitializeComponent();
        var settings = tool.Settings;
        Bind(Record, settings.AfterGames, on => { settings.AfterGames = on; tool.Tracker.Apply(); });
        Bind(Card, settings.AfterGamesCard, on => settings.AfterGamesCard = on);
        Bind(WithAntiCheat, settings.FpsWithAntiCheat, on => settings.FpsWithAntiCheat = on);
        Bind(AskAtStart, settings.AskForFpsAtStart, on => settings.AskForFpsAtStart = on);
        // Afterwards, because the click that took the focus away may be on the list that this rebuilds.
        LabelBox.LostFocus += (_, _) => { if (SaveLabel()) Dispatcher.BeginInvoke(() => Show(Selected), DispatcherPriority.Background); };
        LabelBox.KeyDown += (_, e) => { if (e.Key == Key.Enter && SaveLabel()) Show(Selected); };
        Chart.FormatY = v => v.ToString("0", CultureInfo.InvariantCulture);
        Chart.FormatX = v => v.ToString("0.# min", CultureInfo.InvariantCulture);

        Loaded += (_, _) =>
        {
            tool.Tracker.Changed += OnTracker;
            tool.Permission.Changed += ShowStatus;
            TelemetryService.Shared.Changed += ShowStatus;
            ShowStatus();
            var selected = Selected;
            if (selected.Length > 0) Show(selected);
            else if (tool.Sessions.FirstOrDefault() is { } newest) Open(newest);
            else Show([]);
        };
        Unloaded += (_, _) =>
        {
            tool.Tracker.Changed -= OnTracker;
            tool.Permission.Changed -= ShowStatus;
            TelemetryService.Shared.Changed -= ShowStatus;
            SaveLabel();
        };

        void Bind(CheckBox box, bool value, Action<bool> set)
        {
            box.IsChecked = value;
            box.Click += (_, _) => { set(box.IsChecked == true); tool.Save(); ShowStatus(); };
        }
    }

    /// <summary>Shows a session beside the one before it: that is the comparison people want.</summary>
    public void Open(GameSession session) =>
        Show(SessionComparison.Before(session, _tool.Sessions) is { } before ? [before, session] : [session]);

    /// <summary>Oldest first, so the change reads as before and after.</summary>
    private GameSession[] Selected => [.. List.SelectedItems.Cast<SessionItem>().Select(i => i.Session).OrderBy(s => s.Started)];

    private void OnAllowClick(object sender, RoutedEventArgs e) => _tool.Permission.Ask();

    private void OnTracker()
    {
        ShowStatus();
        Show(Selected);
    }

    private void ShowStatus()
    {
        var settings = _tool.Settings;
        var allowed = TelemetryService.Shared.HelperIsRunning;
        Card.IsEnabled = WithAntiCheat.IsEnabled = AskAtStart.IsEnabled = settings.AfterGames;
        // Windows would ask over the game.
        AllowButton.Visibility = settings.AfterGames && !allowed && _tool.Tracker.Now.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AllowButton.IsEnabled = !_tool.Permission.IsAsking;
        Status.Text =
            !settings.AfterGames ? "Off. Nothing is recorded while you play."
            : _tool.Permission.IsAsking ? "Windows is asking for permission."
            : _tool.Tracker.Now is { Count: > 0 } now ? $"Recording {string.Join(" and ", now)}{(allowed ? "" : ", without FPS")}. Stats appear when you quit."
            : allowed ? "Ready. Stats appear here after you quit a game."
            : _tool.Permission.Problem is { } problem ? $"Only temperatures and load are recorded. {problem}"
            : "Only temperatures and load are recorded. FPS needs administrator permission once each time Essentials starts.";
    }

    // ---- The list ----

    private void Show(GameSession[] select)
    {
        SaveLabel();
        var sessions = _tool.Sessions;
        select = [.. select.Where(sessions.Contains)];
        var games = sessions.GroupBy(s => s.GameKey).Select(g => new GameChoice(g.Key, g.First().Game)).ToArray();
        var chosen = select.Length > 0 ? select[^1].GameKey : (Games.SelectedItem as GameChoice)?.Key;
        _filling = true;
        Games.ItemsSource = games;
        Games.SelectedItem = games.FirstOrDefault(g => g.Key == chosen) ?? games.FirstOrDefault();
        Games.Visibility = games.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        List.ItemsSource = sessions.Where(s => s.GameKey == (Games.SelectedItem as GameChoice)?.Key).Select(s => new SessionItem(s)).ToArray();
        foreach (SessionItem item in List.Items)
            if (select.Contains(item.Session)) List.SelectedItems.Add(item);
        _filling = false;
        ShowResult();
    }

    private void OnGameChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Games.SelectedItem is not GameChoice game) return;
        if (_tool.Sessions.FirstOrDefault(s => s.GameKey == game.Key) is { } newest) Open(newest);
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        if (List.SelectedItems.Count > LineChart.MostSeries && e.AddedItems.Count > 0)
        {
            _filling = true;
            List.SelectedItems.Remove(e.AddedItems[0]);
            _filling = false;
            return;
        }
        SaveLabel();
        ShowResult();
    }

    // ---- The result ----

    private void ShowResult()
    {
        var sessions = Selected;
        ListHint.Text = List.Items.Count > 1 ? $"Tick up to {LineChart.MostSeries} to compare them." : "";
        ListHint.Visibility = List.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Result.Visibility = sessions.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = sessions.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        Empty.Text = _tool.Sessions.Count > 0 ? "Tick a session to see it."
            : $"No games yet. Play one for at least {SessionRecorder.LeastSeconds / 60:0} minutes, then quit it.";
        _labelled = null;
        if (sessions.Length == 0) return;

        var table = new ResultTable(Table, sessions.Length);
        table.Heads([.. sessions.Select(s => (NameOf(s), $"Played {SessionText.Length(s.PlayedSeconds)}"))],
            i => sessions[i].Fps is null ? Brushes.Transparent : Chart.SeriesBrush(sessions.Take(i).Count(s => s.Fps is not null)));
        foreach (var row in SessionComparison.Of(sessions)) table.Add(row);
        table.AddHardware([.. sessions.Select(s => s.Averages)], "Average graphics", "Average processor");

        Chart.Series = [.. sessions.Where(s => s.Fps is not null).Select(s => new ChartSeries(NameOf(s),
            [.. s.Fps!.Timeline.Select(p => p.FromSeconds / 60)], [.. s.Fps.Timeline.Select(p => p.Fps)]))];
        ChartPart.Visibility = Chart.Series.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        Notes.Children.Clear();
        foreach (var session in sessions)
        {
            var name = sessions.Length > 1 ? $"{NameOf(session)}: " : "";
            foreach (var note in SessionText.Notes(session)) Note(name + note);
            foreach (var finding in session.Findings) Note($"{name}{finding.Title}. {finding.Detail}");
        }
        if (sessions.Length > 1)
            Note($"You rarely play the same scenes twice, so FPS differences under {SessionComparison.NoisePercent:0}% mean nothing. To test one setting properly, use Test runs.");

        // The newest ticked session is the one a change was just made for.
        _labelled = sessions[^1];
        LabelBox.Text = _labelled.Label;
        LabelTitle.Text = sessions.Length > 1 ? "What did you change for the newest one?" : "What did you change?";

        void Note(string text)
        {
            var block = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 6) };
            block.SetResourceReference(StyleProperty, "BodyText");
            Notes.Children.Add(block);
        }
    }

    /// <summary>False when nothing changed.</summary>
    private bool SaveLabel()
    {
        if (_labelled is not { } session || session.Label == LabelBox.Text.Trim()) return false;
        session.Label = LabelBox.Text.Trim();
        Try("save the text", () => _tool.SessionStore.Save(session));
        return true;
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        var sessions = Selected;
        var question = sessions.Length == 1 ? $"Delete \"{NameOf(sessions[0])}\"? This can't be undone." : $"Delete these {sessions.Length} sessions? This can't be undone.";
        if (MessageBox.Show(Window.GetWindow(this)!, question, "Benchmark", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _labelled = null;
        Try("delete it", () => { foreach (var session in sessions) _tool.DeleteSession(session); });
        Show([]);
    }

    private void Try(string what, Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Could not {what}: {error.Message}", "Benchmark", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string NameOf(GameSession session) => session.Label.Length > 0 ? session.Label : session.Started.ToString("d MMM HH:mm", CultureInfo.CurrentCulture);

    private sealed record GameChoice(string Key, string Name)
    {
        public override string ToString() => Name;
    }
}

public sealed record SessionItem(GameSession Session)
{
    public string Title => Session.Label.Length > 0 ? Session.Label : Session.Started.ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
    public string Subtitle => string.Join(", ", new[]
    {
        Session.Fps is { } fps ? $"{fps.AverageFps:0} FPS" : null,
        Session.HottestGpu is { } gpu ? $"{gpu:0} °C" : null,
        SessionText.Length(Session.PlayedSeconds),
        Session.Label.Length > 0 ? Session.Started.ToString("d MMM HH:mm", CultureInfo.CurrentCulture) : null,
    }.OfType<string>());
}
