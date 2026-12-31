using Essentials.Telemetry;
using Xunit;

namespace Essentials.Telemetry.Tests;

public class FrameStatsTests
{
    private static double[] Steady(double ms, int count) => [.. Enumerable.Repeat(ms, count)];

    [Fact]
    public void Average_is_frames_divided_by_time_not_the_mean_of_each_frames_fps()
    {
        // 100 frames of 10 ms and 100 of 30 ms: 200 frames in 4 s is 50 FPS. Averaging FPS values would say 66.7.
        var stats = FrameStats.From([.. Steady(10, 100), .. Steady(30, 100)])!;
        Assert.Equal(50, stats.AverageFps, 3);
        Assert.Equal(4, stats.Seconds, 3);
        Assert.Equal(200, stats.Frames);
    }

    [Fact]
    public void Lows_average_the_slowest_frames()
    {
        // 1000 frames: 9 at 40 ms and one at 100 ms are the slowest 1 percent, and the 100 ms one is the slowest 0.1 percent.
        var stats = FrameStats.From([.. Steady(10, 990), .. Steady(40, 9), 100])!;
        Assert.Equal(1000 / 46.0, stats.Low1Fps, 3);
        Assert.Equal(10, stats.Low01Fps, 3);
        Assert.Equal(100, stats.WorstMs, 3);
    }

    [Fact]
    public void Middle_and_p99_come_from_sorted_frame_times()
    {
        var stats = FrameStats.From([.. Enumerable.Range(1, 100).Select(i => (double)i).Reverse()])!;
        Assert.Equal(50, stats.MedianMs, 3);
        Assert.Equal(99, stats.P99Ms, 3);
    }

    [Fact]
    public void Stutter_is_the_share_of_time_in_frames_far_slower_than_their_neighbours()
    {
        var frames = Steady(10, 200);
        frames[100] = 100;
        Assert.Equal(100 / 2090.0 * 100, FrameStats.From(frames)!.StutterPercent, 3);
        Assert.Equal(0, FrameStats.From(Steady(10, 200))!.StutterPercent);
    }

    [Fact]
    public void A_scene_that_simply_runs_slower_is_not_stutter() =>
        Assert.Equal(0, FrameStats.From([.. Steady(5, 200), .. Steady(20, 200)])!.StutterPercent, 0);

    [Fact]
    public void No_frames_gives_no_numbers() => Assert.Null(FrameStats.From([]));
}

public class PresentFilterTests
{
    [Fact]
    public void Graphics_kernel_presents_are_ignored_for_a_program_that_reports_its_own()
    {
        var filter = new PresentFilter();
        filter.Runtime(7, 0xA, 100);
        filter.Kernel(7, 101);
        Assert.Equal([new(7, 0xA, [100])], filter.Drain());
    }

    [Fact]
    public void Vulkan_programs_are_counted_from_the_graphics_kernel()
    {
        var filter = new PresentFilter();
        filter.Kernel(8, 100);
        filter.Kernel(8, 110);
        Assert.Equal([new(8, PresentFilter.KernelStream, [100, 110])], filter.Drain());
    }

    [Fact]
    public void Kernel_presents_count_again_after_the_programs_own_events_stop()
    {
        var filter = new PresentFilter();
        filter.Runtime(7, 0xA, 100);
        filter.Drain();
        filter.Kernel(7, 100 + PresentFilter.RuntimeMemoryMs + 1);
        Assert.Equal(PresentFilter.KernelStream, Assert.Single(filter.Drain()).Stream);
    }

    [Fact]
    public void Draining_empties_it()
    {
        var filter = new PresentFilter();
        filter.Runtime(7, 0xA, 100);
        filter.Drain();
        Assert.Empty(filter.Drain());
    }
}

public class FrameHubTests
{
    private static FrameBatch Batch(int pid, ulong stream, double from, double step, int count) =>
        new(pid, stream, [.. Enumerable.Range(0, count).Select(i => from + i * step)]);

    [Fact]
    public void Live_fps_covers_the_last_second()
    {
        var hub = new FrameHub();
        hub.Add([Batch(1, 1, 0, 20, 100), Batch(1, 1, 2000, 10, 101)], 3000);
        Assert.Equal(100, hub.Live(1)!.Fps, 1);
        Assert.Equal(10, hub.Live(1)!.FrameMs, 3);
    }

    [Fact]
    public void The_busiest_swap_chain_is_the_game()
    {
        var hub = new FrameHub();
        hub.Add([Batch(1, 1, 0, 100, 11), Batch(1, 2, 0, 10, 101)], 1000);
        Assert.Equal(100, hub.Live(1)!.Fps, 1);
    }

    [Fact]
    public void A_program_that_stops_drawing_has_no_frame_rate()
    {
        var hub = new FrameHub();
        hub.Add([Batch(1, 1, 0, 10, 101)], 1000);
        hub.Add([], 3500);
        Assert.Null(hub.Live(1));
    }

    [Fact]
    public void A_very_slow_game_still_has_a_frame_rate()
    {
        var hub = new FrameHub();
        hub.Add([Batch(1, 1, 0, 1000, 6)], 5400);
        Assert.Equal(1, hub.Live(1)!.Fps, 1);
    }

    [Fact]
    public void Recent_lists_frame_times_for_the_graph()
    {
        var hub = new FrameHub();
        hub.Add([Batch(1, 1, 0, 10, 1001)], 10000);
        var recent = hub.Live(1)!.Recent;
        Assert.InRange(recent.Count, 495, 505);
        Assert.All(recent, ms => Assert.Equal(10, ms, 3));
    }

    [Fact]
    public void Listeners_get_every_interval_of_the_main_stream_exactly_once()
    {
        var hub = new FrameHub();
        var got = new List<double>();
        using (hub.Listen(1, got.AddRange))
        {
            hub.Add([Batch(1, 1, 0, 10, 51)], 500);
            hub.Add([Batch(1, 1, 510, 10, 50), Batch(2, 9, 0, 5, 100)], 1000);
        }
        hub.Add([Batch(1, 1, 1010, 10, 50)], 1500);
        Assert.Equal(100, got.Count);
        Assert.All(got, ms => Assert.Equal(10, ms, 3));
    }

    [Fact]
    public void Changing_resolution_makes_a_new_stream_without_inventing_a_frame()
    {
        var hub = new FrameHub();
        var got = new List<double>();
        using var _ = hub.Listen(1, got.AddRange);
        hub.Add([Batch(1, 1, 0, 10, 101)], 1000);
        hub.Add([Batch(1, 2, 4000, 10, 101)], 5000);
        Assert.Equal(200, got.Count);
        Assert.Equal(10, got.Max(), 3);
    }

    [Fact]
    public void Events_that_arrive_out_of_order_never_make_a_negative_frame()
    {
        var hub = new FrameHub();
        var got = new List<double>();
        using var _ = hub.Listen(1, got.AddRange);
        hub.Add([new(1, 1, [0, 20, 10, 30])], 30);
        hub.Add([new(1, 1, [25, 40])], 40);
        Assert.Equal([10, 10, 10, 10], got);
    }

    [Fact]
    public void A_pause_in_drawing_does_not_count_as_one_terrible_frame()
    {
        var hub = new FrameHub();
        hub.Add([Batch(1, 1, 0, 10, 101), Batch(1, 1, 5000, 10, 101)], 6000);
        Assert.Equal(100, hub.Live(1)!.Low1Fps, 1);
        Assert.Equal(10, hub.Live(1)!.Recent.Max(), 3);
    }
}
