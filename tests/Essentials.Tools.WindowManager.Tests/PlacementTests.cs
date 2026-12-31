using Essentials.Tools.WindowManager.Logic;

namespace Essentials.Tools.WindowManager.Tests;

public class PlacementTests
{
    private static readonly PixelRect Work = new(0, 0, 1920, 1040);

    // A normal Windows 11 window: 7 invisible pixels left, right and below, and a 31 pixel title bar.
    private static WindowMetrics Window(int x, int y, int width, int height) => new(
        new PixelRect(x - 7, y, width + 14, height + 7), new PixelRect(x, y, width, height), width - 2, height - 32);

    [Fact]
    public void The_visible_edge_lands_on_the_target_not_the_invisible_border() =>
        Assert.Equal(new PixelRect(-7, 0, 974, 1047), Placement.Visible(Window(50, 60, 800, 600), new PixelRect(0, 0, 960, 1040)));

    [Fact]
    public void Exact_size_counts_what_you_can_see() =>
        Assert.Equal(new PixelRect(43, 60, 1294, 727),
            Placement.Sized(Window(50, 60, 800, 600), 1280, 720, contentOnly: false, Anchor.Keep, Work));

    [Fact]
    public void Content_size_leaves_out_the_title_bar_and_borders()
    {
        var outer = Placement.Sized(Window(50, 60, 800, 600), 1280, 720, contentOnly: true, Anchor.Keep, Work);
        Assert.Equal(new PixelRect(43, 60, 1280 + 2 + 14, 720 + 32 + 7), outer);
    }

    [Fact]
    public void A_window_that_would_stick_out_slides_back_onto_the_screen()
    {
        var outer = Placement.Sized(Window(1500, 900, 300, 100), 1280, 720, false, Anchor.Keep, Work);
        Assert.Equal(1920 - 1280 - 7, outer.X);
        Assert.Equal(1040 - 720, outer.Y);
    }

    [Fact]
    public void A_window_larger_than_the_screen_keeps_its_title_bar_reachable()
    {
        var outer = Placement.Sized(Window(300, 300, 300, 100), 2560, 1440, false, Anchor.Centre, Work);
        Assert.Equal((-7, 0), (outer.X, outer.Y));
    }

    [Fact]
    public void Centre_uses_the_visible_edges()
    {
        var outer = Placement.Sized(Window(0, 0, 800, 600), 1280, 720, false, Anchor.Centre, Work);
        Assert.Equal((320 - 7, 160), (outer.X, outer.Y));
    }

    [Fact]
    public void An_exact_position_is_never_corrected()
    {
        var outer = Placement.Sized(Window(0, 0, 800, 600), 800, 600, false, Anchor.At(1900, -20), Work);
        Assert.Equal((1893, -20), (outer.X, outer.Y));
    }

    [Theory]
    [InlineData(10, 10, 500, 420, true)]   // right and bottom edge pulled
    [InlineData(0, 10, 510, 400, true)]    // left edge pulled
    [InlineData(40, 90, 500, 400, false)]  // moved
    [InlineData(1950, 90, 750, 600, false)] // moved to a screen with other scaling
    public void Tells_a_resize_from_a_move(int x, int y, int width, int height, bool resize) =>
        Assert.Equal(resize, Placement.IsResize(new PixelRect(10, 10, 500, 400), new PixelRect(x, y, width, height)));

    [Fact]
    public void A_saved_spot_on_an_unplugged_screen_comes_back_to_a_real_one()
    {
        PixelRect[] screens = [Work];
        Assert.Equal(new PixelRect(1120, 100, 800, 600), Placement.OntoScreens(new PixelRect(2500, 100, 800, 600), screens));
        Assert.Equal(new PixelRect(5, 5, 800, 600), Placement.OntoScreens(new PixelRect(5, 5, 800, 600), screens));
        Assert.Equal(Work, Placement.OntoScreens(new PixelRect(2500, 0, 2560, 1400), screens));
    }
}
