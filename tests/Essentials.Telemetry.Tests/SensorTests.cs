using Essentials.Telemetry;
using Xunit;

namespace Essentials.Telemetry.Tests;

public class SensorTests
{
    private static SensorReading Read(string part, string hardware, string name, SensorKind kind, double value) =>
        new($"{hardware}/{kind}/{name}", hardware, Enum.Parse<HardwarePart>(part), name, kind, value);

    [Fact]
    public void Key_figures_find_the_processor_temperature_under_each_makers_name()
    {
        Assert.Equal(61, KeyFigures.From([Read("Cpu", "Ryzen", "CCD1 (Tdie)", SensorKind.Temperature, 55), Read("Cpu", "Ryzen", "Core (Tctl/Tdie)", SensorKind.Temperature, 61)]).CpuTemperature);
        Assert.Equal(70, KeyFigures.From([Read("Cpu", "Core i7", "P-Core #1", SensorKind.Temperature, 66), Read("Cpu", "Core i7", "CPU Package", SensorKind.Temperature, 70)]).CpuTemperature);
        Assert.Null(KeyFigures.From([]).CpuTemperature);
    }

    [Fact]
    public void Distance_to_the_limit_is_never_shown_as_the_temperature() =>
        Assert.Null(KeyFigures.From([Read("Cpu", "Core i7", "P-Core #1 Distance to TjMax", SensorKind.Temperature, 34)]).CpuTemperature);

    [Fact]
    public void Key_figures_use_the_graphics_card_with_the_most_memory()
    {
        var figures = KeyFigures.From([
            Read("Gpu", "Radeon Graphics", "GPU Memory Total", SensorKind.Data, 512),
            Read("Gpu", "Radeon Graphics", "GPU Core", SensorKind.Load, 3),
            Read("Gpu", "RTX 4070", "GPU Memory Total", SensorKind.Data, 12282),
            Read("Gpu", "RTX 4070", "GPU Memory Used", SensorKind.Data, 6141),
            Read("Gpu", "RTX 4070", "GPU Core", SensorKind.Load, 97),
            Read("Gpu", "RTX 4070", "GPU Core", SensorKind.Temperature, 66),
            Read("Gpu", "RTX 4070", "GPU Package", SensorKind.Power, 188),
        ]);
        Assert.Equal((97, 66, 188, 6141), (figures.GpuLoad, figures.GpuTemperature, figures.GpuPower, figures.VideoMemoryUsed));
    }

    [Fact]
    public void A_ryzen_with_its_own_graphics_beside_an_nvidia_card_gives_every_figure()
    {
        // The readings of a real 7800X3D with an RTX 5060.
        var figures = KeyFigures.From([
            Read("Cpu", "7800X3D", "Total", SensorKind.Load, 27), Read("Cpu", "7800X3D", "Package", SensorKind.Power, 47.4),
            Read("Gpu", "AMD Radeon(TM) Graphics", "D3D Dedicated Memory Total", SensorKind.Data, 512),
            Read("Gpu", "AMD Radeon(TM) Graphics", "D3D 3D", SensorKind.Load, 2),
            Read("Gpu", "RTX 5060", "GPU Memory Total", SensorKind.Data, 8151), Read("Gpu", "RTX 5060", "D3D 3D", SensorKind.Load, 65),
        ]);
        Assert.Equal((47.4, 65, 8151), (figures.CpuPower, figures.GpuLoad, figures.VideoMemoryTotal));
    }

    [Fact]
    public void Extra_sensors_never_replace_the_power_windows_reports()
    {
        SensorReading windows = Read("Cpu", "C", "Package", SensorKind.Power, 47), none = windows with { Value = 0 }, full = windows with { Value = 50 },
            core = Read("Cpu", "C", "Core #1", SensorKind.Power, 4), heat = Read("Cpu", "C", "Core (Tctl/Tdie)", SensorKind.Temperature, 61);
        Assert.Equal([windows, heat], SensorReading.Merge([windows], [none, heat]));
        Assert.Equal([windows, core], SensorReading.Merge([windows], [full, core]));
        Assert.Equal([full], SensorReading.Merge([], [full]));
        Assert.Empty(SensorReading.Merge([], [none, none with { Name = "CPU Package" }]));
    }

    [Fact]
    public void A_sensor_the_hardware_does_not_really_have_is_left_out()
    {
        Assert.False(SensorReading.IsPlausible(SensorKind.Temperature, 0));
        Assert.False(SensorReading.IsPlausible(SensorKind.Temperature, -55));
        Assert.False(SensorReading.IsPlausible(SensorKind.Temperature, 255));
        Assert.False(SensorReading.IsPlausible(SensorKind.Load, double.NaN));
        Assert.True(SensorReading.IsPlausible(SensorKind.Fan, 0)); // graphics card fans stop when it is cool
        Assert.True(SensorReading.IsPlausible(SensorKind.Temperature, 45));
    }

    [Fact]
    public void History_tracks_lowest_highest_and_average_until_reset()
    {
        var history = new SensorHistory(capacity: 2);
        foreach (var value in new[] { 50d, 70, 60 }) history.Add([Read("Cpu", "C", "T", SensorKind.Temperature, value)]);
        var row = Assert.Single(history.Rows);
        Assert.Equal((60, 50, 70, 60), (row.Now, row.Lowest, row.Highest, row.Average));
        Assert.Equal([70, 60], row.Recent);
        history.Reset();
        Assert.Equal((60, 60, 60, 60), (row.Now, row.Lowest, row.Highest, row.Average));
    }

    [Fact]
    public void A_sensor_that_stops_reporting_has_no_current_value()
    {
        var history = new SensorHistory(10);
        history.Add([Read("Cpu", "C", "T", SensorKind.Temperature, 50)]);
        history.Add([]);
        Assert.Null(Assert.Single(history.Rows).Now);
    }

    [Theory]
    [InlineData(SensorKind.Temperature, 61.26, "61.3 °C")]
    [InlineData(SensorKind.Fan, 1203.4, "1203 RPM")]
    [InlineData(SensorKind.Voltage, 1.2344, "1.234 V")]
    [InlineData(SensorKind.Load, 45.67, "45.7 %")]
    [InlineData(SensorKind.Data, 512, "512 MB")]
    [InlineData(SensorKind.Data, 6144, "6.0 GB")]
    [InlineData(SensorKind.Throughput, 2097152, "2.0 MB/s")]
    [InlineData(SensorKind.Throughput, 2048, "2 KB/s")]
    public void Values_are_written_with_their_unit(SensorKind kind, double value, string text) =>
        Assert.Equal(text, SensorText.Format(kind, value));

    [Fact]
    public void A_log_can_be_opened_in_a_spreadsheet()
    {
        var writer = new StringWriter();
        var log = new SensorLog(writer, [Read("Cpu", "Ryzen, 5", "Tctl", SensorKind.Temperature, 1), Read("Gpu", "RTX", "GPU \"Core\"", SensorKind.Load, 1)]);
        log.Add(new DateTime(2026, 1, 2, 3, 4, 5), [Read("Gpu", "RTX", "GPU \"Core\"", SensorKind.Load, 97.5)]);
        Assert.Equal(["Time,\"Ryzen, 5 Tctl (°C)\",\"RTX GPU \"\"Core\"\" (%)\"", "2026-01-02 03:04:05,,97.5"],
            writer.ToString().Split(writer.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }
}

public class AntiCheatTests
{
    [Fact]
    public void Known_services_are_named_whatever_their_case()
    {
        Assert.Equal("BattlEye", AntiCheat.Find(["explorer", "beservice"], forDriver: false)!.Name);
        Assert.Null(AntiCheat.Find(["explorer", "steam"], forDriver: true));
    }

    [Fact]
    public void Vanguards_tray_icon_blocks_the_driver_but_not_the_overlay()
    {
        // It runs from start-up even when no game does.
        Assert.NotNull(AntiCheat.Find(["vgtray"], forDriver: true));
        Assert.Null(AntiCheat.Find(["vgtray"], forDriver: false));
        Assert.NotNull(AntiCheat.Find(["vgc"], forDriver: false));
    }
}

public class DiagnosisTests
{
    private static KeyFigures[] Samples(KeyFigures figures) => [.. Enumerable.Repeat(figures, 60)];
    private static string[] Titles(IEnumerable<KeyFigures> samples) => [.. Diagnosis.Of([.. samples]).Select(f => f.Title)];

    [Fact]
    public void A_busy_graphics_card_is_named_as_the_limit() =>
        Assert.Contains("The graphics card is the limit", Titles(Samples(new() { GpuLoad = 98, CpuLoad = 45, BusiestCoreLoad = 70 })));

    [Fact]
    public void One_full_processor_core_with_an_idle_graphics_card_is_a_processor_limit() =>
        Assert.Contains("The processor is the limit", Titles(Samples(new() { GpuLoad = 62, CpuLoad = 35, BusiestCoreLoad = 99 })));

    [Fact]
    public void An_idle_desktop_is_not_blamed_on_anything() =>
        Assert.Equal(["Nothing looks held back"], Titles(Samples(new() { GpuLoad = 4, CpuLoad = 6, BusiestCoreLoad = 20, MemoryUsed = 8000, MemoryTotal = 32000 })));

    [Fact]
    public void Without_graphics_readings_it_admits_it_cannot_tell() =>
        Assert.Equal(["Can't tell what the limit is"], Titles(Samples(new() { CpuLoad = 40, BusiestCoreLoad = 60 })));

    [Fact]
    public void Full_memory_is_reported() =>
        Assert.Contains("Memory is nearly full", Titles(Samples(new() { MemoryUsed = 15500, MemoryTotal = 16000 })));

    [Fact]
    public void Full_video_memory_is_reported() =>
        Assert.Contains("Video memory is nearly full", Titles(Samples(new() { VideoMemoryUsed = 7900, VideoMemoryTotal = 8192 })));

    [Fact]
    public void Heat_with_falling_clock_is_throttling_but_heat_alone_is_not_called_that()
    {
        var hot = Samples(new() { CpuTemperature = 96, CpuClock = 4800, CpuLoad = 80 });
        Assert.Contains("The processor runs hot", Titles(hot));
        var slowed = Samples(new() { CpuTemperature = 80, CpuClock = 4800, CpuLoad = 80 }).Concat(Samples(new() { CpuTemperature = 97, CpuClock = 3600, CpuLoad = 80 }));
        Assert.Contains("Heat is slowing the processor", Titles(slowed));
    }

    [Fact]
    public void A_short_look_gives_no_verdict() =>
        Assert.Equal("Not enough data yet", Assert.Single(Diagnosis.Of([new() { GpuLoad = 99 }])).Title);
}
