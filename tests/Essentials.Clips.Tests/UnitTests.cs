using Essentials.Tools.Clips.Engine;

namespace Essentials.Clips.Tests;

public class UnitTests
{
    [Fact]
    public void Trying_again_waits_longer_each_time_but_never_gives_up() =>
        Assert.Equal([2, 4, 8, 16, 32, 60, 60], new[] { 1, 2, 3, 4, 5, 6, 5000 }.Select(attempt => ClipMath.RetryWait(attempt).TotalSeconds));

    [Theory]
    [InlineData(2560, 1440, 0, 2560, 1440)]
    [InlineData(2560, 1440, 1080, 1920, 1080)]
    [InlineData(3440, 1440, 1080, 2580, 1080)]
    [InlineData(1281, 721, 0, 1280, 720)]
    [InlineData(800, 600, 1080, 800, 600)]
    public void Recording_size_keeps_shape_and_is_even(int w, int h, int max, int ew, int eh) =>
        Assert.Equal((ew, eh), ClipMath.Scale(w, h, max));

    [Fact]
    public void Turned_video_fits_the_box_after_turning()
    {
        var (w, h) = ClipMath.Fit(1920, 1080, 500, 1000, 90);
        Assert.True(h <= 500 && w <= 1000);
        Assert.Equal((100, 50), ClipMath.Fit(100, 50, 4000, 4000));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(65.9, "1:05")]
    [InlineData(3725, "1:02:05")]
    [InlineData(double.NaN, "0:00")]
    public void Clock_reads_like_a_clock(double s, string text) => Assert.Equal(text, ClipMath.Clock(s));

    [Fact] public void Clock_tenths() => Assert.Equal("0:59.9", ClipMath.Clock(59.99, true));

    [Fact]
    public void Clip_names_are_safe_and_unique()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var now = new DateTime(2026, 12, 30, 21, 5, 9);
        var first = ClipMath.NewPath(folder, "What? A/B: \"x\"", now);
        Assert.Equal("What AB x 2026-12-30 21.05.09.mp4", Path.GetFileName(first));
        File.WriteAllText(first, "");
        Assert.EndsWith("(2).mp4", ClipMath.NewPath(folder, "What? A/B: \"x\"", now));
        Assert.StartsWith("Clip ", Path.GetFileName(ClipMath.NewPath(folder, "???", now)));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Jittery_frames_at_the_same_rate_are_all_used_once()
    {
        var random = new Random(1);
        var pacer = new FramePacer(60);
        int used = 0, filled = 0;
        for (var i = 0; i < 6000; i++)
        {
            var slots = pacer.Next(i / 60.0 + random.NextDouble() * 0.007, false);
            filled += slots.Fill;
            if (slots.Use) used++;
        }
        Assert.InRange(used, 5998, 6000);
        Assert.InRange(filled, 0, 2);
    }

    [Theory]
    [InlineData(144)]
    [InlineData(59.94)]
    [InlineData(30)]
    [InlineData(24)]
    public void Any_capture_rate_comes_out_at_sixty(double rate)
    {
        var pacer = new FramePacer(60);
        long next = 0;
        for (var i = 0; i < rate * 20; i++)
        {
            var slots = pacer.Next(i / rate, false);
            if (slots.Fill > 0 || slots.Use) Assert.Equal(next, slots.First);
            next += slots.Fill + (slots.Use ? 1 : 0);
        }
        Assert.InRange(next, 1196, 1202);
    }

    [Fact]
    public void Repeats_keep_a_still_screen_going_but_never_replace_a_new_frame()
    {
        var pacer = new FramePacer(60);
        long total = 0, fresh = 0;
        // A real frame at 60 Hz, with a repeat between each, as the capture does at twice the rate.
        for (var i = 0; i < 600; i++)
        {
            var real = pacer.Next(i / 60.0, false);
            var repeat = pacer.Next((i + 0.5) / 60.0, true);
            fresh += real.Use ? 1 : 0;
            total += real.Fill + (real.Use ? 1 : 0) + repeat.Fill + (repeat.Use ? 1 : 0);
        }
        Assert.Equal(600, fresh);
        Assert.InRange(total, 600, 601);
        for (var i = 0; i < 1200; i++) { var s = pacer.Next(10 + i / 120.0, true); total += s.Fill + (s.Use ? 1 : 0); }
        Assert.InRange(total, 1198, 1202);
    }

    [Fact]
    public void Sleep_leaves_a_gap_instead_of_hours_of_frames()
    {
        var pacer = new FramePacer(60);
        pacer.Next(0, false);
        var slots = pacer.Next(3600, false);
        Assert.True(slots.Fill < 5);
        Assert.Equal(216000, slots.First);
    }

    [Fact]
    public void A_fast_sound_card_does_not_drift_away()
    {
        // 200 parts per million fast for ten minutes would end up 120 ms out.
        var lane = new AudioLane();
        const double truth = 48000 * 1.0002;
        var block = new float[480 * 2];
        var output = new float[480 * 2];
        long sent = 0, position = 0;
        double worst = 0;
        while (sent < truth * 600)
        {
            var time = sent / truth;
            for (var i = 0; i < 480; i++) block[i * 2] = block[i * 2 + 1] = (float)((sent + i) / truth % 1);
            lane.Write(time, block);
            sent += 480;
            if (time < 0.3) continue;
            lane.Read(position, output);
            // The sample says when it was made. Compare that with where it ended up.
            var off = Math.Abs(output[480] - (position + 240) / 48000.0 % 1);
            if (time > 1 && off < 0.5) worst = Math.Max(worst, off);
            position += 480;
        }
        Assert.InRange(worst, 0, 0.012);
    }

    [Fact]
    public void Silence_between_sounds_keeps_its_length()
    {
        var lane = new AudioLane();
        var beep = Enumerable.Repeat(0.5f, 960).ToArray();
        lane.Write(0.1, beep);
        lane.Write(1.1, beep);
        var all = new float[48000 * 2 * 2];
        lane.Read(0, all);
        Assert.Equal(0, all[4799 * 2]);
        Assert.Equal(0.5f, all[4800 * 2]);
        Assert.Equal(0, all[(4800 + 480) * 2]);
        Assert.Equal(0.5f, all[52800 * 2]);
    }

    [Fact]
    public void Mixing_never_clips()
    {
        Assert.Equal(0.5f, AudioLane.Limit(0.5f));
        Assert.InRange(AudioLane.Limit(2f), 0.9f, 1f);
        Assert.InRange(AudioLane.Limit(-2f), -1f, -0.9f);
    }

    [Fact]
    public void Srt_files_are_read()
    {
        var cues = Subtitles.ParseSrt("\uFEFF1\r\n00:00:01,500 --> 00:00:03,000\r\n<i>Hello</i> &amp; hi\r\nthere\r\n\r\n2\r\n00:01:00,000 --> 00:01:02,000 X1:1\r\n{\\an8}Up\r\n");
        Assert.Equal(new SubtitleCue(1.5, 3, "Hello & hi\nthere"), cues[0]);
        Assert.Equal(new SubtitleCue(60, 62, "Up"), cues[1]);
    }
}

public class FfmpegLoadTests
{
    [Fact]
    public void A_file_that_Windows_blocked_is_explained() =>
        Assert.Contains("Smart App Control", Ffmpeg.Explain("avformat-63.dll", "Unable to load DLL: An Application Control policy has blocked this file. (0x800711C7)"));

    [Fact]
    public void A_missing_file_is_named()
    {
        var text = Ffmpeg.Explain("avformat-63.dll", "not found");
        Assert.Contains("avformat-63.dll", text);
        Assert.DoesNotContain("Smart App Control", text);
    }
}
