using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;
using Microsoft.Win32;

namespace Essentials.Tools.Benchmark;

public partial class BenchmarkView : UserControl
{
    private static readonly (string Text, int Seconds)[] Delays = [("No", 0), ("3 s", 3), ("5 s", 5), ("10 s", 10)];
    private static readonly (string Text, int Seconds)[] Lengths = [("30 s", 30), ("60 s", 60), ("2 minutes", 120), ("5 minutes", 300), ("Until I stop", 0)];

    private readonly BenchmarkTool _tool;
    private bool _filling;

    public BenchmarkView(BenchmarkTool tool)
    {
        _tool = tool;
        InitializeComponent();
        var settings = tool.Settings;
        LabelBox.Text = settings.Label;
        LabelBox.TextChanged += (_, _) => settings.Label = LabelBox.Text;
        LabelBox.LostFocus += (_, _) => tool.Save();
        Fill(Delay, Delays, settings.DelaySeconds, v => settings.DelaySeconds = v);
        Fill(Length, Lengths, settings.LengthSeconds, v => settings.LengthSeconds = v);
        Shortcut.Text = settings.Shortcut.Length == 0 ? "None" : settings.Shortcut;
        Shortcut.Chosen = text =>
        {
            if (!tool.SetShortcut(text)) return false;
            tool.Save();
            ShowStatus();
            return true;
        };
        Sounds.IsChecked = settings.Sounds;
        Sounds.Click += (_, _) => { settings.Sounds = Sounds.IsChecked == true; tool.Save(); };
        Chart.FormatY = ms => ms.ToString("0.# ms", CultureInfo.InvariantCulture);
        Chart.FormatX = s => s.ToString("0.# s", CultureInfo.InvariantCulture);

        Loaded += (_, _) =>
        {
            tool.Recording.Changed += ShowStatus;
            tool.Recording.Finished += OnFinished;
            ShowStatus();
            ShowRuns(Selected.Length > 0 ? Selected : [.. tool.Runs.Take(1)]);
        };
        Unloaded += (_, _) =>
        {
            tool.Recording.Changed -= ShowStatus;
            tool.Recording.Finished -= OnFinished;
            tool.Save();
        };

        void Fill(ComboBox box, (string Text, int Seconds)[] choices, int value, Action<int> set)
        {
            box.ItemsSource = choices.Select(c => c.Text);
            box.SelectedIndex = Math.Max(0, Array.FindIndex(choices, c => c.Seconds == value));
            set(choices[box.SelectedIndex].Seconds);
            box.SelectionChanged += (_, _) => { set(choices[box.SelectedIndex].Seconds); tool.Save(); };
        }
    }

    /// <summary>Oldest first, so the change reads as before and after.</summary>
    private BenchmarkRun[] Selected => [.. RunList.SelectedItems.Cast<RunItem>().Select(i => i.Run).OrderBy(r => r.Started)];

    private void OnStartClick(object sender, RoutedEventArgs e) => _tool.Recording.Toggle();

    private void ShowStatus()
    {
        var recording = _tool.Recording;
        StartButton.Content = recording.Step switch { RecordingStep.Idle => "Start", RecordingStep.Recording => "Stop", _ => "Cancel" };
        Status.Text = recording.Message.Length > 0 ? recording.Message
            : _tool.Settings.Shortcut.Length > 0 ? $"Press Start and switch to your game, or press {_tool.Settings.Shortcut} while playing."
            : "Press Start and switch to your game.";
    }

    private void OnFinished(BenchmarkRun run)
    {
        // Keep the last run beside the new one when it is the same game: that is the comparison people want.
        var before = _tool.Runs.Skip(1).FirstOrDefault(r => r.Game == run.Game);
        ShowRuns(before is null ? [run] : [run, before]);
    }

    private void ShowRuns(IReadOnlyCollection<BenchmarkRun> select)
    {
        _filling = true;
        RunList.ItemsSource = _tool.Runs.Select(r => new RunItem(r)).ToArray();
        foreach (RunItem item in RunList.Items)
            if (select.Contains(item.Run)) RunList.SelectedItems.Add(item);
        _filling = false;
        ShowResult();
    }

    private void OnRunsSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        if (RunList.SelectedItems.Count > LineChart.MostSeries && e.AddedItems.Count > 0)
        {
            _filling = true;
            RunList.SelectedItems.Remove(e.AddedItems[0]);
            _filling = false;
            return;
        }
        ShowResult();
    }

    // ---- The result ----

    private void ShowResult()
    {
        var runs = Selected;
        ListHint.Text = _tool.Runs.Count == 0 ? "" : $"Tick up to {LineChart.MostSeries} runs to compare them.";
        Result.Visibility = runs.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = runs.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        Empty.Text = _tool.Runs.Count == 0
            ? "No runs yet. Record one with your current settings, change a setting, then record the same section again."
            : "Tick a run to see it.";
        if (runs.Length == 0) return;

        RenameButton.IsEnabled = ExportButton.IsEnabled = runs.Length == 1;
        BuildTable(runs);
        Chart.Series = [.. runs.Select(r => new ChartSeries(NameOf(r), Seconds(r.FrameMs), r.FrameMs))];
        // One long freeze would squash the rest of the line. The table still shows it.
        var typical = runs.Max(r => r.Stats() is { } s ? Math.Max(s.P99Ms * 2, s.MedianMs * 6) : 0);
        Chart.CapY = Math.Max(20, typical);

        Notes.Children.Clear();
        foreach (var run in runs)
        {
            var name = runs.Length > 1 ? $"{NameOf(run)}: " : "";
            foreach (var problem in RunCheck.Problems(run)) Note(name + problem);
            foreach (var finding in run.Findings) Note($"{name}{finding.Title}. {finding.Detail}");
        }
        foreach (var problem in runs.Select(r => RunCheck.RepeatProblem(r, _tool.Runs)).OfType<string>().Distinct()) Note(problem);
        if (runs.Select(r => r.Game).Distinct().Count() > 1) Note("These runs are from different games, so the difference says nothing about settings.");
        if (runs.Length > 1) Note($"Differences under {ComparisonRow.NoisePercent:0}% are normal noise between runs.");

        void Note(string text)
        {
            var block = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 6) };
            block.SetResourceReference(StyleProperty, "BodyText");
            Notes.Children.Add(block);
        }
    }

    private void BuildTable(BenchmarkRun[] runs)
    {
        Table.Children.Clear();
        Table.RowDefinitions.Clear();
        Table.ColumnDefinitions.Clear();
        Table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        foreach (var _ in runs) Table.ColumnDefinitions.Add(new ColumnDefinition());

        Row();
        for (var i = 0; i < runs.Length; i++)
        {
            var head = new StackPanel();
            var key = new StackPanel { Orientation = Orientation.Horizontal };
            if (runs.Length > 1) key.Children.Add(new Rectangle { Width = 12, Height = 4, RadiusX = 2, RadiusY = 2, Fill = Chart.SeriesBrush(i), Margin = new Thickness(0, 2, 7, 0) });
            key.Children.Add(Text(NameOf(runs[i]), "BodyText", bold: true));
            head.Children.Add(key);
            head.Children.Add(Text($"{runs[i].Game}, {runs[i].Stats()?.Seconds:0} s", "MutedText", 12));
            Place(head, i + 1);
        }
        foreach (var row in RunComparison.Of(runs))
        {
            Row();
            Place(Text(row.Name, "MutedText"), 0);
            for (var i = 0; i < runs.Length; i++)
            {
                var cell = new WrapPanel();
                cell.Children.Add(Text(row.Values[i]?.ToString(row.Format, CultureInfo.InvariantCulture) ?? "–", "BodyText", bold: true));
                if (row.Changes[i] is { } change)
                {
                    // Words as well as a sign, because for some rows less is better.
                    var meaning = row.Meaning(i) switch { ChangeMeaning.Better => "better", ChangeMeaning.Worse => "worse", _ => "same" };
                    cell.Children.Add(Text($"  {change.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)}% {meaning}", "MutedText", 12.5));
                }
                Place(cell, i + 1);
            }
        }
        Hardware("Graphics", h => Join((h.GpuLoad, "0'%'"), (h.GpuTemperature, "0 °C"), (h.GpuPower, "0 W")));
        Hardware("Processor", h => Join((h.CpuLoad, "0'%'"), (h.CpuTemperature, "0 °C"), (h.CpuPower, "0 W")));

        void Hardware(string name, Func<KeyFigures, string> text)
        {
            if (runs.All(r => text(r.Hardware).Length == 0)) return;
            Row();
            Place(Text(name, "MutedText"), 0);
            for (var i = 0; i < runs.Length; i++) Place(Text(text(runs[i].Hardware), "BodyText"), i + 1);
        }

        static string Join(params (double? Value, string Format)[] parts) =>
            string.Join(", ", parts.Where(p => p.Value is not null).Select(p => p.Value!.Value.ToString(p.Format, CultureInfo.InvariantCulture)));

        void Row()
        {
            if (Table.RowDefinitions.Count > 0)
            {
                var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
                line.SetResourceReference(Border.BackgroundProperty, "LineBrush");
                Grid.SetColumnSpan(line, runs.Length + 1);
                Grid.SetRow(line, Table.RowDefinitions.Count - 1);
                Table.Children.Add(line);
            }
            Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        void Place(FrameworkElement element, int column)
        {
            element.Margin = new Thickness(0, 5, 8, 6);
            Grid.SetColumn(element, column);
            Grid.SetRow(element, Table.RowDefinitions.Count - 1);
            Table.Children.Add(element);
        }

        static TextBlock Text(string text, string style, double? size = null, bool bold = false)
        {
            var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            block.SetResourceReference(StyleProperty, style);
            if (size is { } s) block.FontSize = s;
            if (bold) block.FontWeight = FontWeights.SemiBold;
            return block;
        }
    }

    private static double[] Seconds(double[] frameMs)
    {
        var times = new double[frameMs.Length];
        double sum = 0;
        for (var i = 0; i < times.Length; i++) times[i] = (sum += frameMs[i]) / 1000;
        return times;
    }

    private static string NameOf(BenchmarkRun run) => run.Label.Length > 0 ? run.Label : run.Started.ToString("t", CultureInfo.CurrentCulture);

    // ---- Buttons under the result ----

    private void OnRenameClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not [var run]) return;
        run.Label = LabelBox.Text.Trim();
        Try("change the run", () => _tool.Store.Save(run));
        ShowRuns([run]);
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not [var run]) return;
        var name = string.Concat($"{run.Game} {run.Label} {run.Started:yyyy-MM-dd HH.mm}".Split(System.IO.Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog { FileName = name, DefaultExt = ".csv", Filter = "CSV for spreadsheets|*.csv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        Try("save the file", () =>
        {
            using var writer = new StreamWriter(dialog.FileName);
            RunExport.Frames(run, writer);
        });
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        var runs = Selected;
        var question = runs.Length == 1 ? $"Delete \"{NameOf(runs[0])}\"? This can't be undone." : $"Delete these {runs.Length} runs? This can't be undone.";
        if (MessageBox.Show(Window.GetWindow(this)!, question, "Benchmark", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Try("delete the run", () => { foreach (var run in runs) _tool.Delete(run); });
        ShowRuns([]);
    }

    private void Try(string what, Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Could not {what}: {error.Message}", "Benchmark", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

public sealed record RunItem(BenchmarkRun Run)
{
    public string Title => Run.Label.Length > 0 ? Run.Label : Run.Game;
    public string Subtitle => string.Create(CultureInfo.CurrentCulture, $"{Run.Stats()?.AverageFps:0} FPS, {Run.Game}, {Run.Started:d MMM HH:mm}");
}
