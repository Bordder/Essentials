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
    public void Numbers_this_pc_does_not_report_are_left_out() =>
        Assert.Empty(OverlayContent.Build([OverlayItem.CpuPower, OverlayItem.GpuClock], Live, Figures, null));

    [Fact]
    public void Frame_rate_shows_a_dash_while_nothing_is_drawing() =>
        Assert.Equal("–", Assert.Single(Assert.Single(OverlayContent.Build([OverlayItem.Fps], null, Figures, null)).Values).Text);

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
    public void A_full_screen_game_shows_its_own_rate_without_a_label() =>
        Assert.Equal(new FrameSource(Live, null), FrameSource.Pick(Live, "eldenring", fillsScreen: true, Desktop));

    [Fact]
    public void An_app_in_a_window_is_named_beside_its_rate() =>
        Assert.Equal(new FrameSource(Live, "chrome"), FrameSource.Pick(Live, "chrome", fillsScreen: false, Desktop));

    [Fact]
    public void An_app_that_draws_nothing_gives_way_to_the_desktop()
    {
        Assert.Equal(new FrameSource(Desktop, "desktop"), FrameSource.Pick(null, "notepad", fillsScreen: false, Desktop));
        Assert.Equal(new FrameSource(null, "desktop"), FrameSource.Pick(null, null, fillsScreen: false, null));
    }

    [Fact]
    public void A_loading_game_never_borrows_the_desktops_rate() =>
        Assert.Equal(new FrameSource(null, null), FrameSource.Pick(null, "eldenring", fillsScreen: true, Desktop));

    [Fact]
    public void The_label_sits_on_the_frame_rate_line_and_long_names_are_cut()
    {
        var line = Assert.Single(OverlayContent.Build([OverlayItem.Fps], Live, Figures, null, source: "a-very-long-program-name"));
        Assert.Equal(["142", "a-very-long-pro…"], line.Values.Select(v => v.Text));
    }
}
