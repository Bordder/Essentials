namespace Essentials.ImageResizer.Tests;

public class SizeTests
{
    private static SizePreset Px(int w, int h, FitMode fit = FitMode.Fit) => new("Test", w, h, SizeUnit.Pixels, fit);

    private static (int, int, int, int) Plan(int w, int h, SizePreset preset, bool shrink = true, bool turn = false)
    {
        var plan = SizeMath.Plan(w, h, preset, shrink, turn);
        return (plan.Width, plan.Height, plan.CropWidth, plan.CropHeight);
    }

    [Theory]
    [InlineData(4000, 3000, 1280, 720, 960, 720)]
    [InlineData(4000, 1000, 1280, 720, 1280, 320)]
    [InlineData(4000, 3000, 1000, 0, 1000, 750)]
    [InlineData(4000, 3000, 0, 300, 400, 300)]
    public void Fit_keeps_the_shape(int w, int h, int boxW, int boxH, int outW, int outH) =>
        Assert.Equal((outW, outH, outW, outH), Plan(w, h, Px(boxW, boxH)));

    [Fact] public void A_side_never_becomes_zero() => Assert.Equal((100, 1, 100, 1), Plan(10_000, 10, Px(100, 100)));

    [Fact] public void Fill_covers_the_box_then_cuts() => Assert.Equal((1440, 1080, 1080, 1080), Plan(4000, 3000, Px(1080, 1080, FitMode.Fill)));

    [Fact] public void Stretch_ignores_the_shape() => Assert.Equal((500, 500, 500, 500), Plan(4000, 3000, Px(500, 500, FitMode.Stretch)));

    [Fact] public void Percent_scales_both_sides() =>
        Assert.Equal((2000, 1500, 2000, 1500), Plan(4000, 3000, new SizePreset("Half", 50, 0, SizeUnit.Percent)));

    [Fact] public void Percent_can_differ_per_side() =>
        Assert.Equal((2000, 3000, 2000, 3000), Plan(4000, 3000, new SizePreset("x", 50, 100, SizeUnit.Percent)));

    [Fact] public void Only_shrink_leaves_small_pictures_alone() => Assert.Equal((640, 480, 640, 480), Plan(640, 480, Px(1920, 1080)));

    [Fact] public void Growing_works_when_allowed() => Assert.Equal((1440, 1080, 1440, 1080), Plan(640, 480, Px(1920, 1080), shrink: false));

    [Fact] public void Only_shrink_with_fill_keeps_the_boxs_shape_without_growing() =>
        Assert.Equal((800, 600, 600, 600), Plan(800, 600, Px(1000, 1000, FitMode.Fill)));

    [Fact] public void Only_shrink_with_stretch_never_grows_a_side() =>
        Assert.Equal((800, 400, 800, 400), Plan(800, 600, Px(1000, 400, FitMode.Stretch)));

    [Fact] public void Portrait_pictures_turn_the_box() => Assert.Equal((1080, 1440, 1080, 1440), Plan(3000, 4000, Px(1920, 1080), turn: true));

    [Fact] public void Landscape_pictures_turn_a_portrait_box() => Assert.Equal((1440, 1080, 1440, 1080), Plan(4000, 3000, Px(1080, 1920), turn: true));

    [Fact] public void A_single_side_is_never_turned() => Assert.Equal((1000, 1333, 1000, 1333), Plan(3000, 4000, Px(1000, 0), turn: true));

    [Theory]
    [InlineData(0, 0, SizeUnit.Pixels, FitMode.Fit)]
    [InlineData(-1, 10, SizeUnit.Pixels, FitMode.Fit)]
    [InlineData(30_001, 10, SizeUnit.Pixels, FitMode.Fit)]
    [InlineData(1_001, 0, SizeUnit.Percent, FitMode.Fit)]
    [InlineData(100, 0, SizeUnit.Pixels, FitMode.Fill)]
    public void Bad_sizes_are_explained(int w, int h, SizeUnit unit, FitMode fit) => Assert.NotNull(new SizePreset("x", w, h, unit, fit).Problem());

    [Theory]
    [InlineData(1280, 720, SizeUnit.Pixels, "1280 × 720")]
    [InlineData(1280, 0, SizeUnit.Pixels, "1280 wide")]
    [InlineData(0, 720, SizeUnit.Pixels, "720 high")]
    [InlineData(50, 0, SizeUnit.Percent, "50%")]
    [InlineData(50, 70, SizeUnit.Percent, "50% × 70%")]
    public void Sizes_read_well(int w, int h, SizeUnit unit, string text) => Assert.Equal(text, new SizePreset("x", w, h, unit).Describe());
}

public class NameTests
{
    [Fact] public void Fills_in_every_part() =>
        Assert.Equal("cat-Small-960x720", FileNames.Build("{name}-{size}-{width}x{height}", "cat", "Small", 960, 720));

    [Fact] public void Removes_characters_windows_forbids() =>
        Assert.Equal("cat (4-3 big-)", FileNames.Build("{name} ({size})", "cat", "4:3 big?", 1, 1));

    [Fact] public void Drops_trailing_dots_and_spaces() => Assert.Equal("cat", FileNames.Build("{name}. ", "cat", "s", 1, 1));

    [Fact] public void A_name_holding_a_token_is_left_as_it_is() => Assert.Equal("{size} S", FileNames.Build("{name} {size}", "{size}", "S", 1, 1));

    [Theory]
    [InlineData("")]
    [InlineData("resized")]
    [InlineData(@"{name}\x")]
    [InlineData("{name}?")]
    public void Bad_patterns_are_explained(string pattern) => Assert.NotNull(FileNames.PatternProblem(pattern));

    [Fact] public void The_default_pattern_is_fine() => Assert.Null(FileNames.PatternProblem(FileNames.DefaultPattern));
}
