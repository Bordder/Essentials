using Essentials.Telemetry;
using Xunit;

namespace Essentials.Telemetry.Tests;

public class OverlayTests
{
    private static readonly LiveFrames Live = new(142.4, 7.02, 98.6, [7, 7, 8]);
    private static readonly KeyFigures Figures = new()
    {
        CpuLoad = 45.4, CpuTemperature = 62, GpuLoad = 97, GpuTemperature = 66.4, GpuPower = 188, MemoryUsed = 15360, MemoryTotal = 32768,
    };

    [Fact]
    public void Only_chosen_items_show_and_each_part_shares_a_line()
    {
        var lines = OverlayContent.Build([OverlayItem.Fps, OverlayItem.CpuLoad, OverlayItem.CpuTemperature, OverlayItem.GpuLoad, OverlayItem.Memory], Live, Figures, null);
        Assert.Equal(["FPS|142", "GPU|97%", "CPU|45%,62°", "RAM|15.0 GB"], lines.Select(l => $"{l.Label}|{string.Join(',', l.Values.Select(v => v.Text))}"));
    }

    [Fact]
    public void Every_chosen_item_shows_even_without_a_reading()
    {
        var lines = OverlayContent.Build(Enum.GetValues<OverlayItem>(), null, new KeyFigures(), null);
        Assert.Equal(["FPS|–", "1% low|–", "Frame|– ms", "GPU|–%,–°,– W,– MHz", "VRAM|– GB", "CPU|–%,–°,– W,– MHz", "RAM|– GB"],
            lines.SkipLast(1).Select(l => $"{l.Label}|{string.Join(',', l.Values.Select(v => v.Text))}"));
        Assert.Equal("Time", lines[^1].Label);
    }

    [Fact]
    public void Chosen_items_without_a_reading_are_listed_for_the_page()
    {
        Assert.Equal([OverlayItem.GpuClock, OverlayItem.CpuPower], OverlayContent.Missing([OverlayItem.CpuPower, OverlayItem.CpuLoad, OverlayItem.GpuClock, OverlayItem.Fps], Figures));
        Assert.Empty(OverlayContent.Missing([OverlayItem.CpuLoad], Figures));
    }

    [Fact]
    public void Heat_over_the_limit_is_marked()
    {
        var lines = OverlayContent.Build([OverlayItem.CpuTemperature, OverlayItem.GpuTemperature], Live, Figures, warnAt: 65);
        Assert.True(lines.Single(l => l.Label == "GPU").Values[0].Warn);
        Assert.False(lines.Single(l => l.Label == "CPU").Values[0].Warn);
    }

    [Theory]
    [InlineData(OverlayWhen.Always, false, false, false, true)]
    [InlineData(OverlayWhen.Always, false, true, false, false)]
    [InlineData(OverlayWhen.FullScreen, false, false, false, false)]
    [InlineData(OverlayWhen.FullScreen, true, false, false, true)]
    [InlineData(OverlayWhen.Always, true, true, false, false)]
    [InlineData(OverlayWhen.Always, true, true, true, true)]
    public void An_anti_cheat_hides_the_overlay_unless_the_person_allowed_it(OverlayWhen when, bool fullScreen, bool antiCheat, bool allowed, bool shows) =>
        Assert.Equal(shows, OverlayContent.ShouldShow(when, fullScreen, antiCheat, allowed));

    private static readonly LiveFrames Desktop = new(60, 16.7, 40, [16, 17]);

    [Fact]
    public void The_program_in_front_comes_first_and_the_desktop_stands_in_outside_games()
    {
        Assert.Same(Live, OverlayContent.PickFrames(Live, fillsScreen: false, Desktop));
        Assert.Same(Desktop, OverlayContent.PickFrames(null, fillsScreen: false, Desktop));
    }

    [Fact]
    public void A_loading_game_never_borrows_the_desktops_rate() =>
        Assert.Null(OverlayContent.PickFrames(null, fillsScreen: true, Desktop));
}
