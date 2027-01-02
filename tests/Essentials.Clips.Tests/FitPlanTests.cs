using Essentials.Tools.Clips.Engine;

namespace Essentials.Clips.Tests;

public class FitPlanTests
{
    [Theory]
    [InlineData(20, 30, 1920, 1080, 60, 1080, 60)]
    [InlineData(20, 60, 1920, 1080, 60, 720, 60)]
    [InlineData(20, 120, 2560, 1440, 120, 540, 60)]
    [InlineData(20, 240, 1920, 1080, 60, 540, 30)]
    [InlineData(20, 60, 1080, 1920, 30, 1920, 30)] // a phone held upright
    [InlineData(50, 10, 1280, 720, 60, 720, 60)]   // never enlarged
    public void Size_limit_picks_a_sensible_picture(int megabytes, double seconds, int width, int height, double fps, int expectedHeight, int expectedFps)
    {
        var plan = ClipMath.PlanFor(megabytes * 1_000_000L, seconds, width, height, fps, hasSound: true);
        Assert.Equal((expectedHeight, expectedFps), (plan.Height, plan.Fps));
        Assert.True((plan.VideoRate + plan.AudioRate) * seconds / 8 < megabytes * 1_000_000);
    }

    [Fact]
    public void An_hour_does_not_fit_in_twenty_megabytes() => Assert.False(ClipMath.PlanFor(20_000_000, 3600, 1920, 1080, 60, true).IsPossible);
}
