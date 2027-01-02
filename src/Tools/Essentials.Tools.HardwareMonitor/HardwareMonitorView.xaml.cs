using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Essentials.Core;
using Essentials.Telemetry;
using Essentials.Telemetry.Windows;

namespace Essentials.Tools.HardwareMonitor;

public partial class HardwareMonitorView : UserControl
{
    private readonly HardwareMonitorTool _tool;
    private readonly TelemetryService _telemetry = TelemetryService.Shared;
    private readonly ObservableCollection<SensorRowView> _rows = [];
    private readonly ICollectionView _shown;
    private IDisposable? _sensors;

    private static readonly (string Name, Func<SensorReading, bool> Test)[] Filters =
    [
        ("Main sensors", r => !IsDetail(r)),
        ("Everything", _ => true),
        ("Temperatures", r => r.Kind == SensorKind.Temperature),
        ("Fans", r => r.Kind is SensorKind.Fan or SensorKind.Control),
        ("Voltages", r => r.Kind is SensorKind.Voltage or SensorKind.Current),
        ("Power", r => r.Kind == SensorKind.Power),
        ("Clocks", r => r.Kind == SensorKind.Clock),
        ("Load", r => r.Kind == SensorKind.Load),
    ];

    public HardwareMonitorView(HardwareMonitorTool tool)
    {
        _tool = tool;
        InitializeComponent();
        _shown = CollectionViewSource.GetDefaultView(_rows);
        _shown.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SensorRowView.Hardware)));
        _shown.SortDescriptions.Add(new SortDescription(nameof(SensorRowView.Order), ListSortDirection.Ascending));
        _shown.Filter = item => Filters[Math.Max(0, Filter.SelectedIndex)].Test(((SensorRowView)item).Row.Info);
        Filter.ItemsSource = Filters.Select(f => f.Name);
        Filter.SelectedIndex = 0;
        Sensors.ItemsSource = _shown;
        Chart.FormatX = seconds => seconds > -0.5 ? "now" : $"{-seconds:0} s ago";

        Loaded += (_, _) =>
        {
            _sensors ??= _telemetry.UseSensors();
            _telemetry.Updated += Refresh;
            _telemetry.Changed += ShowDriver;
            ShowDriver();
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            _telemetry.Updated -= Refresh;
            _telemetry.Changed -= ShowDriver;
            _sensors?.Dispose();
            _sensors = null;
        };
    }

    private static bool IsDetail(SensorReading r) =>
        r.Name.StartsWith("Thread ") || r.Name.StartsWith("D3D ") || r.Name.Contains("Distance to TjMax") || r.Name.EndsWith("VID");

    private void Refresh()
    {
        if (Window.GetWindow(this) is { IsVisible: false }) return; // nobody is looking
        ShowTiles(_telemetry.Figures);

        var history = _tool.History.Rows;
        for (var i = _rows.Count; i < history.Count; i++) _rows.Add(new SensorRowView(history[i], i));
        foreach (var row in _rows) row.Refresh();
        ShowChart();
        ShowSession();
    }

    private void ShowTiles(KeyFigures f)
    {
        CpuBig.Text = Percent(f.CpuLoad);
        CpuMeter.Value = f.CpuLoad ?? 0;
        CpuMore.Text = Join((SensorKind.Temperature, f.CpuTemperature), (SensorKind.Power, f.CpuPower), (SensorKind.Clock, f.CpuClock));
        GpuBig.Text = Percent(f.GpuLoad);
        GpuMeter.Value = f.GpuLoad ?? 0;
        GpuMore.Text = Join((SensorKind.Temperature, f.GpuTemperature), (SensorKind.Power, f.GpuPower), (SensorKind.Fan, f.GpuFan));
        var share = f.MemoryUsed / f.MemoryTotal * 100;
        MemoryBig.Text = Percent(share);
        MemoryMeter.Value = share ?? 0;
        MemoryMore.Text = f is { MemoryUsed: { } used, MemoryTotal: { } total }
            ? $"{SensorText.Format(SensorKind.Data, used)} of {SensorText.Format(SensorKind.Data, total)}" : "";

        static string Percent(double? value) => value is { } v ? $"{v:0}%" : "–";
        static string Join(params (SensorKind Kind, double? Value)[] parts) => string.Join("  ·  ", parts.Where(p => p.Value is not null)
            .Select(p => p.Kind is SensorKind.Temperature or SensorKind.Power ? $"{p.Value:0} {SensorText.Unit(p.Kind)}" : SensorText.Format(p.Kind, p.Value!.Value)));
    }

    // ---- Sensor list ----

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => _shown?.Refresh();

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        _tool.History.Reset();
        foreach (var row in _rows) row.Refresh();
    }

    private void OnSensorSelected(object sender, SelectionChangedEventArgs e) => ShowChart();

    private void ShowChart()
    {
        if (Sensors.SelectedItem is not SensorRowView { Row: var row })
        {
            ChartTitle.Text = "Click a sensor to see its last five minutes.";
            Chart.Visibility = Visibility.Collapsed;
            return;
        }
        Chart.Visibility = Visibility.Visible;
        var kind = row.Info.Kind;
        double[] values = [.. row.Recent];
        ChartTitle.Text = $"{row.Info.Hardware}, {((SensorRowView)Sensors.SelectedItem).Name}";
        Chart.FormatY = v => SensorText.Format(kind, v);
        Chart.FromZero = kind is not (SensorKind.Temperature or SensorKind.Voltage);
        Chart.LeastRange = kind switch { SensorKind.Load or SensorKind.Control => 100, SensorKind.Voltage => 0.1, SensorKind.Temperature => 20, SensorKind.Throughput => 1 << 20, _ => 10 };
        Chart.Series = [new(row.Info.Name, [.. values.Select((_, i) => (double)(i - values.Length + 1))], values)];
    }

    // ---- Sensors that need the driver ----

    private void ShowDriver()
    {
        (DriverTitle.Text, DriverText.Text, DriverButton.Content) = _telemetry.DriverAdvice;
        DriverSite.Visibility = _telemetry.DriverState == FeatureState.On && _telemetry.DriverInstalled == false ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnDriverClick(object sender, RoutedEventArgs e) => await _telemetry.SwitchDriverAsync();

    private void OnDriverSiteClick(object sender, RoutedEventArgs e) => Open("https://pawnio.eu/");

    // ---- Sessions ----

    private void ShowSession()
    {
        var session = _tool.Current;
        SessionButton.Content = session?.IsRunning == true ? "Stop session" : "Start session";
        SessionText.Text = session switch
        {
            null => "",
            { Problem: { } problem } => problem,
            { IsRunning: true } => $"Running for {session.Length:h\\:mm\\:ss}",
            _ => $"Last session: {session.Length:h\\:mm\\:ss}",
        };
        Findings.ItemsSource = session?.Findings;
    }

    private void OnSessionClick(object sender, RoutedEventArgs e)
    {
        if (_tool.Current?.IsRunning == true) _tool.EndSession();
        else
        {
            try { _tool.BeginSession(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                SessionText.Text = $"Could not make the folder for the log: {error.Message}";
                return;
            }
        }
        ShowSession();
    }

    private void OnLogsClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_tool.LogFolder);
        Open(_tool.LogFolder);
    }

    private static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
}

public sealed class SensorRowView(SensorRow row, int index) : Observable
{
    public SensorRow Row { get; } = row;
    public string Hardware => Row.Info.Hardware;

    /// <summary>One part often has a load, a temperature and a clock under the same name.</summary>
    public string Name
    {
        get
        {
            var word = Row.Info.Kind switch
            {
                SensorKind.Temperature => "temperature", SensorKind.Load => "load", SensorKind.Clock => "clock", SensorKind.Power => "power",
                SensorKind.Voltage => "voltage", SensorKind.Current => "current", SensorKind.Control => "speed setting", _ => "",
            };
            var plain = word.Length == 0 || Row.Info.Part == HardwarePart.Memory || Row.Info.Name.Contains(word, StringComparison.OrdinalIgnoreCase);
            return plain ? Row.Info.Name : $"{Row.Info.Name} {word}";
        }
    }

    /// <summary>Parts in a fixed order, then the kinds of reading, then the order the hardware lists them in.</summary>
    public int Order { get; } = (int)row.Info.Part * 1_000_000 + (int)row.Info.Kind * 10_000 + index;

    public string Now => Row.Now is { } now ? Text(now) : "–";
    public string Lowest => Text(Row.Lowest);
    public string Highest => Text(Row.Highest);
    public string Average => Text(Row.Average);

    public void Refresh()
    {
        Raise(nameof(Now));
        Raise(nameof(Lowest));
        Raise(nameof(Highest));
        Raise(nameof(Average));
    }

    private string Text(double value) => SensorText.Format(Row.Info.Kind, value);
}
