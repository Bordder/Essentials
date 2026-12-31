using Essentials.Telemetry;
using Xunit;

namespace Essentials.Telemetry.Tests;

public class BenchmarkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static BenchmarkRun Run(string label, double ms, int count = 6000, string game = "game") => new()
    {
        Game = game, Label = label, Started = new DateTime(2026, 1, 2, 3, 4, 5), FrameMs = [.. Enumerable.Repeat(ms, count)],
    };

    [Fact]
    public void Recording_waits_for_the_delay_and_stops_at_its_length()
    {
        var recorder = new RunRecorder(delaySeconds: 3, lengthSeconds: 10);
        recorder.AddFrames([10, 10]);
        Assert.Equal(RecorderState.Waiting, recorder.Tick(2.9));
        Assert.Equal(RecorderState.Recording, recorder.Tick(3));
        recorder.AddFrames([.. Enumerable.Repeat(10d, 500)]);
        Assert.Equal(RecorderState.Recording, recorder.Tick(8));
        recorder.AddFrames([.. Enumerable.Repeat(10d, 700)]);
        Assert.Equal(RecorderState.Done, recorder.Tick(15));
        Assert.Equal(1000, recorder.Frames.Count);
    }

    [Fact]
    public void Recording_ends_when_the_game_stops_drawing()
    {
        var recorder = new RunRecorder(0, 60);
        recorder.Tick(0);
        recorder.AddFrames([10]);
        Assert.Equal(RecorderState.Recording, recorder.Tick(1));
        Assert.Equal(RecorderState.Done, recorder.Tick(1 + RunRecorder.GiveUpSeconds + 0.1));
    }

    [Fact]
    public void Without_a_length_it_records_until_stopped()
    {
        var recorder = new RunRecorder(0, 0);
        recorder.Tick(0);
        for (var second = 1; second < 600; second++)
        {
            recorder.AddFrames([500, 500]);
            Assert.Equal(RecorderState.Recording, recorder.Tick(second));
        }
        recorder.Stop();
        Assert.Equal(RecorderState.Done, recorder.Tick(600));
    }

    [Fact]
    public void Saved_runs_come_back_newest_first_and_can_be_deleted()
    {
        var store = new RunStore(_folder);
        var old = Run("Low", 10);
        var recent = Run("High", 20);
        recent.Started = old.Started.AddMinutes(5);
        store.Save(old);
        store.Save(recent);
        File.WriteAllText(Path.Combine(_folder, "broken.json"), "{");

        var problems = new List<string>();
        var runs = store.Load(problems.Add);
        Assert.Equal(["High", "Low"], runs.Select(r => r.Label));
        Assert.Equal(6000, runs[0].FrameMs.Length);
        Assert.Contains("broken.json", Assert.Single(problems));

        store.Delete(recent);
        Assert.Equal("Low", Assert.Single(store.Load(_ => { })).Label);
    }

    [Fact]
    public void Comparing_shows_the_change_from_the_first_run()
    {
        var rows = RunComparison.Of([Run("Low", 10), Run("High", 12.5)]);
        var average = rows.First(r => r.Name == "Average FPS");
        Assert.Equal([100, 80], average.Values.Select(v => v!.Value));
        Assert.Equal(-20, average.Changes[1]!.Value, 3);
        Assert.Null(average.Changes[0]);
        Assert.Equal(ChangeMeaning.Worse, average.Meaning(1));
        Assert.Equal(ChangeMeaning.Worse, rows.First(r => r.Name == "Slowest frame").Meaning(1)); // higher is worse
    }

    [Fact]
    public void A_change_within_normal_noise_is_not_called_better_or_worse() =>
        Assert.Equal(ChangeMeaning.Same, RunComparison.Of([Run("A", 10), Run("B", 9.85)]).First().Meaning(1));

    [Fact]
    public void Short_runs_and_long_freezes_are_flagged()
    {
        Assert.Contains(RunCheck.Problems(Run("", 10, 500)), p => p.Contains("short"));
        var frozen = Run("", 10);
        frozen.FrameMs[100] = 1500;
        Assert.Contains(RunCheck.Problems(frozen), p => p.Contains("froze"));
        Assert.Empty(RunCheck.Problems(Run("", 10)));
    }

    [Fact]
    public void Repeats_of_one_setting_that_disagree_are_flagged()
    {
        Assert.NotNull(RunCheck.RepeatProblem(Run("High", 10), [Run("High", 11)]));
        Assert.Null(RunCheck.RepeatProblem(Run("High", 10), [Run("High", 10.1)]));
        Assert.Null(RunCheck.RepeatProblem(Run("High", 10), [Run("Low", 5), Run("High", 5, game: "other")]));
        Assert.Null(RunCheck.RepeatProblem(Run("", 10), [Run("", 5)])); // unlabelled runs are not claimed to match
    }

    [Fact]
    public void Exported_frames_have_time_and_frame_time()
    {
        var writer = new StringWriter();
        RunExport.Frames(Run("High", 10, 2), writer);
        Assert.Equal(["Time (s),Frame time (ms)", "0.0100,10.0000", "0.0200,10.0000"], writer.ToString().Split(writer.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Messages_survive_the_trip_to_the_helper_and_back()
    {
        var message = new HelperMessage { Now = 12.5, Frames = [new(5, ulong.MaxValue, [1.25, 2.5])], Sensors = [new("a", "b", HardwarePart.Cpu, "c", SensorKind.Fan, 900)] };
        var back = Wire.Read<HelperMessage>(Wire.Write(message))!;
        Assert.Equal(message.Frames, back.Frames);
        Assert.Equal(message.Sensors, back.Sensors);
        Assert.Equal(12.5, back.Now);
        Assert.DoesNotContain('\n', Wire.Write(message));
        Assert.Null(Wire.Read<HelperMessage>("not json"));
    }
}
