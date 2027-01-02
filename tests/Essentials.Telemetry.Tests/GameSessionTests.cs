using Essentials.Telemetry;
using Xunit;

namespace Essentials.Telemetry.Tests;

public class GameSessionTests
{
    private static SessionRecorder Recorder() => new("steam:1", "Some Game", new DateTime(2027, 1, 2, 20, 0, 0)) { FpsMissing = FpsMissing.None };

    /// <summary>Plays for a while, a second at a time.</summary>
    private static void Play(SessionRecorder recorder, int seconds, double ms, KeyFigures? figures = null, bool inFront = true)
    {
        for (var i = 0; i < seconds; i++)
        {
            recorder.Tick(1, inFront);
            recorder.AddFrames([.. Enumerable.Repeat(ms, (int)(1000 / ms))]);
            recorder.AddSample(figures ?? new KeyFigures());
        }
    }

    private static GameSession Session(double fps, double? gpu = null, int day = 1, string key = "a") => new()
    {
        GameKey = key, Game = "Game", Started = new DateTime(2027, 1, day), PlayedSeconds = 3600, HottestGpu = gpu,
        Fps = fps == 0 ? null : new SessionFps(3600, fps, fps * 0.7, fps * 0.5, 4, 0, [new(10, 80)], []),
    };

    [Fact]
    public void A_short_session_is_not_kept()
    {
        var recorder = Recorder();
        Play(recorder, 119, 10);
        Assert.Null(recorder.Build());
        Play(recorder, 1, 10);
        Assert.NotNull(recorder.Build());
    }

    [Fact]
    public void Time_in_the_background_does_not_count()
    {
        var recorder = Recorder();
        Play(recorder, 200, 10, new KeyFigures { GpuTemperature = 70 });
        Play(recorder, 1000, 100, new KeyFigures { GpuTemperature = 90 }, inFront: false);
        recorder.Tick(0.25, true);
        recorder.AddFrames([900, 900]); // the switch back itself
        Play(recorder, 100, 10, new KeyFigures { GpuTemperature = 70 });
        var session = recorder.Build()!;
        Assert.Equal(300, session.PlayedSeconds);
        Assert.Equal(100, session.Fps!.AverageFps, 1);
        Assert.Equal(0, session.Fps.Stutters);
        Assert.Equal(70, session.HottestGpu);
    }

    [Fact]
    public void Bins_agree_with_the_exact_maths()
    {
        var random = new Random(7);
        var frames = Enumerable.Range(0, 50_000).Select(_ => 6 + random.NextDouble() * 3 + (random.Next(300) == 0 ? random.NextDouble() * 80 : 0)).ToArray();
        var bins = new FrameBins();
        foreach (var frame in frames) bins.Add(frame);
        var exact = FrameStats.From(frames)!;
        Assert.Equal(exact.AverageFps, bins.Count * 1000 / bins.TotalMs, 6);
        Assert.InRange(bins.Low(100) / exact.Low1Fps, 0.999, 1.001);
        Assert.InRange(bins.Low(1000) / exact.Low01Fps, 0.999, 1.001);
    }

    [Fact]
    public void Stutters_close_together_count_once_and_the_worst_come_first()
    {
        var recorder = Recorder();
        Play(recorder, 60, 10);
        recorder.AddFrames([60, 10, 10, 120, 10]);
        Play(recorder, 60, 10);
        recorder.AddFrames([200]);
        Play(recorder, 60, 10);
        var fps = recorder.Build()!.Fps!;
        Assert.Equal(2, fps.Stutters);
        Assert.Equal([200, 120], fps.Worst.Select(s => s.Ms));
        Assert.Equal([120, 60], fps.Worst.Select(s => s.AtSeconds));
    }

    [Fact]
    public void Only_the_five_worst_stutters_are_listed_but_all_are_counted()
    {
        var recorder = Recorder();
        for (var i = 1; i <= 12; i++)
        {
            Play(recorder, 20, 10);
            recorder.AddFrames([100 + i * 7 % 12]);
        }
        Play(recorder, 20, 10);
        var fps = recorder.Build()!.Fps!;
        Assert.Equal(12, fps.Stutters);
        Assert.Equal([111, 110, 109, 108, 107], fps.Worst.Select(s => s.Ms));
    }

    [Fact]
    public void A_slow_scene_and_a_blip_too_short_to_see_are_not_stutter()
    {
        var recorder = Recorder();
        Play(recorder, 100, 4);
        recorder.AddFrames([15]);
        Play(recorder, 100, 50);
        Assert.Equal(0, recorder.Build()!.Fps!.Stutters);
    }

    [Fact]
    public void Pauses_are_counted_and_left_out_of_the_frame_rate()
    {
        var recorder = Recorder();
        Play(recorder, 100, 10);
        recorder.AddFrames([8000]);
        Play(recorder, 100, 10);
        var fps = recorder.Build()!.Fps!;
        Assert.Equal(1, fps.Pauses);
        Assert.Equal(100, fps.AverageFps, 1);
        Assert.Equal(0, fps.Stutters);
    }

    [Fact]
    public void One_wrong_reading_is_not_the_highest_temperature()
    {
        var recorder = Recorder();
        Play(recorder, 100, 10, new KeyFigures { GpuTemperature = 71 });
        Play(recorder, 1, 10, new KeyFigures { GpuTemperature = 120 });
        Play(recorder, 5, 10, new KeyFigures { GpuTemperature = 74 });
        Play(recorder, 100, 10, new KeyFigures { GpuTemperature = 70 });
        var session = recorder.Build()!;
        Assert.Equal(74, session.HottestGpu);
        Assert.Null(session.HottestCpu);
    }

    [Fact]
    public void Without_a_frame_rate_the_rest_is_kept_with_the_reason()
    {
        var recorder = Recorder();
        Play(recorder, 300, 10, new KeyFigures { GpuTemperature = 65 });
        recorder.FpsMissing = FpsMissing.AntiCheat;
        var session = recorder.Build()!;
        Assert.Null(session.Fps);
        Assert.Equal(FpsMissing.AntiCheat, session.FpsMissing);
        Assert.Equal(65, session.HottestGpu);
        Assert.Contains(SessionText.Notes(session), n => n.Contains("anti-cheat"));

        Assert.Equal(FpsMissing.NoFrames, NoFrames().FpsMissing);

        static GameSession NoFrames()
        {
            var quiet = Recorder();
            quiet.Tick(300, true);
            return quiet.Build()!;
        }
    }

    [Fact]
    public void The_timeline_covers_the_session()
    {
        var recorder = Recorder();
        Play(recorder, 100, 10);
        Play(recorder, 100, 20);
        var line = recorder.Build()!.Fps!.Timeline;
        Assert.InRange(line.Length, 19, 20);
        Assert.Equal(100, line[2].Fps);
        Assert.Equal(50, line[^1].Fps);
        Assert.InRange(line[^1].FromSeconds, 185, 195);
    }

    [Fact]
    public void Small_differences_between_sessions_mean_nothing()
    {
        var rows = SessionComparison.Of([Session(100, 70), Session(104, 71), Session(110, 75)]);
        var fps = rows.Single(r => r.Name == "Average FPS");
        Assert.Equal([ChangeMeaning.None, ChangeMeaning.Same, ChangeMeaning.Better], [fps.Meaning(0), fps.Meaning(1), fps.Meaning(2)]);
        var heat = rows.Single(r => r.Name == "Hottest graphics");
        Assert.Equal([ChangeMeaning.Same, ChangeMeaning.Worse], [heat.Meaning(1), heat.Meaning(2)]);
        Assert.DoesNotContain(rows, r => r.Name == "Hottest processor");
    }

    [Fact]
    public void The_headline_compares_with_the_last_session_of_the_same_game()
    {
        var last = Session(100, 75, day: 1);
        var now = Session(120, 70, day: 4);
        GameSession[] all = [now, Session(0, day: 3), Session(300, day: 2, key: "b"), last];
        Assert.Same(last, SessionComparison.Before(now, all));
        Assert.Equal("20% more FPS and a graphics card 5 °C cooler than last time.", SessionComparison.Headline(now, last));
        Assert.Equal("About the same FPS as last time.", SessionComparison.Headline(Session(101, 75), last));
        Assert.Null(SessionComparison.Headline(now, null));
    }

    [Fact]
    public void Sessions_survive_saving()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var recorder = Recorder();
            Play(recorder, 200, 10, new KeyFigures { GpuTemperature = 70 });
            var store = new SessionStore(folder);
            store.Save(recorder.Build(interrupted: true)!);
            store.Save(recorder.Build()!); // the finished one replaces the one saved on the way
            var back = Assert.Single(store.Load(problem => Assert.Fail(problem)));
            Assert.False(back.Interrupted);
            Assert.Equal(100, back.Fps!.AverageFps, 1);
            Assert.NotEmpty(back.Fps.Timeline);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(150, "2 min")]
    [InlineData(3600, "1 h")]
    [InlineData(4320, "1 h 12 min")]
    public void Lengths_read_naturally(double seconds, string text) => Assert.Equal(text, SessionText.Length(seconds));
}
