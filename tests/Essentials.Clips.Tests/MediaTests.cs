using System.Diagnostics;
using System.Runtime.InteropServices;
using Essentials.Tools.Clips.Engine;
using FFmpeg.AutoGen;

namespace Essentials.Clips.Tests;

/// <summary>A tone that starts at once, like a sound card would deliver it.</summary>
internal sealed class ToneInput(double hertz) : IAudioInput
{
    private volatile bool _stop;
    private Thread? _thread;
    public void Start(AudioLane lane, Func<long, double> clock)
    {
        _thread = new Thread(() =>
        {
            var block = new float[960];
            long sent = 0;
            var start = clock(Stopwatch.GetTimestamp());
            while (!_stop)
            {
                while (start + (sent + 480) / 48000.0 > clock(Stopwatch.GetTimestamp())) Thread.Sleep(2);
                for (var i = 0; i < 480; i++) block[i * 2] = block[i * 2 + 1] = 0.4f * MathF.Sin((float)((sent + i) * hertz * 2 * Math.PI / 48000 % (2 * Math.PI)));
                lane.Write(start + sent / 48000.0, block);
                sent += 480;
            }
        }) { IsBackground = true };
        _thread.Start();
    }
    public void Dispose() { _stop = true; _thread?.Join(); }
}

/// <summary>Swallows sound at the speed a sound card would.</summary>
internal sealed class ClockedOutput : IAudioOutput
{
    private readonly Lock _gate = new();
    private double _buffered;
    private long _tick = Stopwatch.GetTimestamp();
    private bool _paused = true;
    public double Heard;
    private void Run() { var now = Stopwatch.GetTimestamp(); var passed = (now - _tick) / (double)Stopwatch.Frequency; _tick = now; if (_paused) return; var used = Math.Min(_buffered, passed); _buffered -= used; Heard += used; }
    public double Buffered { get { lock (_gate) { Run(); return _buffered; } } }
    public bool Works => true;
    public bool Paused { set { lock (_gate) { Run(); _paused = value; } } }
    public float Volume { set { } }
    public void Write(ReadOnlySpan<float> samples) { lock (_gate) { Run(); _buffered += samples.Length / 2 / 48000.0; } }
    public void Clear() { lock (_gate) { Run(); _buffered = 0; } }
    public void Dispose() { }
}

public sealed class ClipFixture : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("clips").FullName;
    public string Clip { get; }
    public string Replay { get; }
    public double ReplaySeconds { get; }

    public ClipFixture()
    {
        Ffmpeg.Load();
        // The name checks that non-English file names work.
        Clip = Path.Combine(Folder, "Größe クリップ.mp4");
        Replay = Path.Combine(Folder, "replay.mp4");
        using var recorder = new Recorder(new RecorderOptions
        {
            Capture = "testsrc2=size=1280x720:rate=60,realtime,format=bgra",
            Video = new VideoSettings(0, 0, 60, 8_000_000),
            Computer = new ToneInput(440),
            Microphone = new ToneInput(880),
            SeparateTracks = true,
            ReplaySeconds = 4,
            ReplayFolder = Path.Combine(Folder, "buffer"),
        });
        recorder.Start().GetAwaiter().GetResult();
        Thread.Sleep(1500);
        recorder.BeginRecording(Clip);
        Thread.Sleep(5000);
        ReplaySeconds = recorder.SaveReplay(Replay, 3).GetAwaiter().GetResult();
        recorder.EndRecording().GetAwaiter().GetResult();
        Frames = recorder.Frames;
    }

    public (long Written, long Repeated) Frames { get; }
    public string Out(string name) => Path.Combine(Folder, name);
    public void Dispose() => Directory.Delete(Folder, true);
}

public unsafe class MediaTests(ClipFixture clips) : IClassFixture<ClipFixture>
{
    internal sealed record Stats(int Pictures, double FirstPicture, double LastPicture, double LongestGap, double SoundSeconds, double FirstSound, double Loudness);

    /// <summary>Decodes a whole file and measures it.</summary>
    internal static Stats Measure(string path, int? audioTrack = null)
    {
        using var reader = new MediaReader(path);
        if (audioTrack is { } track) reader.SelectAudio(reader.Details.Audio[track].Stream);
        var frame = ffmpeg.av_frame_alloc();
        int pictures = 0; double first = double.NaN, last = 0, gap = 0, sound = 0, firstSound = double.NaN, energy = 0; long samples = 0;
        var end = false;
        while (!end)
        {
            var packet = reader.ReadPacket();
            end = packet is null;
            foreach (var stream in new[] { reader.VideoStream, reader.AudioStream })
            {
                if (stream < 0 || packet is not null && packet->stream_index != stream) continue;
                reader.Send(stream, packet);
                while (reader.Receive(stream, frame, out _))
                {
                    var time = reader.Time(frame, stream);
                    if (stream == reader.VideoStream)
                    {
                        if (pictures++ == 0) first = time; else gap = Math.Max(gap, time - last);
                        last = time;
                    }
                    else
                    {
                        if (double.IsNaN(firstSound)) firstSound = time;
                        sound += frame->nb_samples / (double)frame->sample_rate;
                        var values = (float*)frame->data[0];
                        for (var i = 0; i < frame->nb_samples; i++, samples++) energy += values[i] * values[i];
                    }
                }
            }
            ffmpeg.av_packet_free(&packet);
        }
        ffmpeg.av_frame_free(&frame);
        return new Stats(pictures, first, last, gap, sound, firstSound, Math.Sqrt(energy / Math.Max(1, samples)));
    }

    [Fact]
    public void Recording_has_every_frame_and_sound_in_step()
    {
        var stats = Measure(clips.Clip);
        Assert.InRange(stats.FirstPicture, 0, 0.001);
        Assert.InRange(stats.LastPicture, 4.7, 6.5);
        Assert.InRange(stats.LongestGap, 0, 1 / 60.0 + 0.001);
        Assert.InRange(stats.Pictures, stats.LastPicture * 60, stats.LastPicture * 60 + 2);
        Assert.InRange(stats.FirstSound, -0.03, 0.03);
        Assert.InRange(stats.SoundSeconds, stats.LastPicture - 0.35, stats.LastPicture + 0.1);
        Assert.True(clips.Frames.Repeated < clips.Frames.Written / 10, $"{clips.Frames}");
    }

    [Fact]
    public void Separate_tracks_hold_what_they_say()
    {
        using (var reader = new MediaReader(clips.Clip))
            Assert.Equal(["Everything", "Computer", "Microphone"], reader.Details.Audio.Select(track => track.Label));
        double mix = Measure(clips.Clip, 0).Loudness, one = Measure(clips.Clip, 1).Loudness, two = Measure(clips.Clip, 2).Loudness;
        Assert.InRange(one, 0.26, 0.3);
        Assert.InRange(two, 0.26, 0.3);
        Assert.InRange(mix, 0.35, 0.43);
    }

    [Fact]
    public void Replay_saves_the_last_seconds()
    {
        var stats = Measure(clips.Replay);
        Assert.InRange(clips.ReplaySeconds, 3, 4.2);
        Assert.InRange(stats.LastPicture, 2.9, 4.2);
        Assert.InRange(stats.FirstPicture, 0, 0.001);
        Assert.InRange(stats.LongestGap, 0, 1 / 60.0 + 0.001);
        Assert.InRange(stats.FirstSound, -0.03, 0.03);
        Assert.Empty(Directory.GetFiles(Path.Combine(clips.Folder, "buffer")));
    }

    /// <summary>Clipping runs all day. Writing it to the disk would be hundreds of gigabytes a day.</summary>
    [Theory]
    [InlineData(64_000, 0, 0)]
    [InlineData(500, 1, 9)] // most of it has to go to files
    [InlineData(0, 1, 9)]
    public void Replay_stays_off_the_disk_while_it_fits_in_memory(int kilobytes, int fewest, int most)
    {
        var folder = clips.Out($"memory{kilobytes}");
        var seen = new List<string>();
        Directory.CreateDirectory(folder);
        using (var watcher = new FileSystemWatcher(folder))
        {
            watcher.Created += (_, e) => { lock (seen) seen.Add(e.FullPath); };
            watcher.EnableRaisingEvents = true;
            using var recorder = new Recorder(new RecorderOptions
            {
                Capture = "testsrc2=size=1280x720:rate=30,realtime,format=bgra",
                Video = new VideoSettings(0, 0, 30, 8_000_000),
                ReplaySeconds = 4,
                ReplayFolder = folder,
                ReplayMemory = kilobytes * 1000L,
            });
            recorder.Start().GetAwaiter().GetResult();
            Thread.Sleep(5000);
            var clip = clips.Out($"memory{kilobytes}.mp4");
            Assert.InRange(recorder.SaveReplay(clip, 4).GetAwaiter().GetResult(), 3.5, 6.5);
            var stats = Measure(clip);
            Assert.InRange(stats.LastPicture, 3.4, 6.5);
            Assert.InRange(stats.LongestGap, 0, 1 / 30.0 + 0.001);
        }
        Assert.InRange(seen.Count, fewest, most);
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void Clip_length_can_change_while_it_runs()
    {
        using var recorder = new Recorder(new RecorderOptions
        {
            Capture = "testsrc2=size=640x360:rate=30,realtime,format=bgra",
            Video = new VideoSettings(0, 0, 30, 2_000_000),
            ReplaySeconds = 1,
            ReplayFolder = clips.Out("b3"),
        });
        recorder.Start().GetAwaiter().GetResult();
        Thread.Sleep(1500);
        recorder.ReplaySeconds = 30;
        Thread.Sleep(5000);
        // One second plus the slack would hold about three; the longer length also keeps what was there before it changed.
        Assert.InRange(recorder.SaveReplay(clips.Out("longer.mp4"), 30).GetAwaiter().GetResult(), 5.5, 8);
        recorder.ReplaySeconds = 2;
        Assert.InRange(recorder.SaveReplay(clips.Out("shorter.mp4"), 2).GetAwaiter().GetResult(), 1.9, 3.2);
    }

    [Fact]
    public void A_recording_cut_off_by_a_crash_still_plays()
    {
        var path = clips.Out("crash.mp4");
        var copy = clips.Out("crash-copy.mp4");
        using (var recorder = new Recorder(new RecorderOptions
        {
            Capture = "testsrc2=size=640x360:rate=30,realtime,format=bgra",
            Video = new VideoSettings(0, 0, 30, 2_000_000),
            Computer = new ToneInput(440),
            ReplayFolder = clips.Out("b2"),
        }))
        {
            recorder.Start().GetAwaiter().GetResult();
            recorder.BeginRecording(path);
            Thread.Sleep(4500);
            // What is on the disk right now is what a power cut would leave.
            using var live = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var target = File.Create(copy);
            live.CopyTo(target);
        }
        Assert.InRange(Measure(copy).LastPicture, 1.5, 4.5);
    }

    [Fact]
    public void Lossless_cut_starts_at_a_key_frame_and_keeps_all_sound_tracks()
    {
        var target = clips.Out("cut.mp4");
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = target, Start = 1.4, End = 3.4 }, null, default);
        var stats = Measure(target);
        Assert.InRange(stats.FirstPicture, 0, 0.001);
        Assert.InRange(stats.LastPicture, 1.9, 3.1);
        Assert.InRange(stats.FirstSound, -0.03, 0.03);
        using var reader = new MediaReader(target);
        Assert.Equal(3, reader.Details.Audio.Count);
    }

    [Fact]
    public void Exact_cut_has_the_exact_length()
    {
        var target = clips.Out("exact.mp4");
        double reported = 0;
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = target, Start = 1.4, End = 3.4, Kind = ExportKind.Encode, MaxHeight = 480 }, new Direct(v => reported = v), default);
        var stats = Measure(target);
        Assert.InRange(stats.Pictures, 119, 121);
        Assert.InRange(stats.SoundSeconds, 1.98, 2.05);
        Assert.InRange(stats.Loudness, 0.3, 0.43);
        Assert.True(reported > 0.9);
        using var reader = new MediaReader(target);
        Assert.Equal(480, reader.Details.Height);
        Assert.Equal(852, reader.Details.Width);
    }

    [Fact]
    public void Exact_cut_can_drop_the_sound()
    {
        var target = clips.Out("mute.mp4");
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = target, Start = 0, End = 1, Kind = ExportKind.Encode, Mute = true }, null, default);
        using var reader = new MediaReader(target);
        Assert.Empty(reader.Details.Audio);
    }

    [Fact]
    public void Fitting_a_size_stays_under_it()
    {
        var target = clips.Out("small.mp4");
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = target, Start = 0, End = 4, Kind = ExportKind.FitSize, MaxBytes = 700_000 }, null, default);
        Assert.InRange(new FileInfo(target).Length, 250_000, 700_000);
        Assert.InRange(Measure(target).LastPicture, 3.9, 4.01);
    }

    [Fact]
    public void A_clip_that_fits_already_is_not_encoded_again()
    {
        using var reader = new MediaReader(clips.Clip);
        var target = clips.Out("same.mp4");
        var options = new ExportOptions { Source = clips.Clip, Target = target, Start = 0, End = reader.Details.Duration, Kind = ExportKind.FitSize, MaxBytes = 50_000_000 };
        Assert.True(Exporter.CanSendAsIs(options, reader.Details, new FileInfo(clips.Clip).Length));
        Exporter.Run(options, null, default);
        Assert.Equal(Measure(clips.Clip).Pictures, Measure(target).Pictures);
        Assert.InRange(new FileInfo(target).Length, new FileInfo(clips.Clip).Length * 0.95, new FileInfo(clips.Clip).Length * 1.05);
    }

    [Fact]
    public void A_short_part_is_not_blown_up_to_the_limit()
    {
        var target = clips.Out("part.mp4");
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = target, Start = 1, End = 2, Kind = ExportKind.FitSize, MaxBytes = 50_000_000 }, null, default);
        Assert.InRange(Measure(target).LastPicture, 0.95, 1.01);
        Assert.True(new FileInfo(target).Length < new FileInfo(clips.Clip).Length);
    }

    [Fact]
    public void A_tight_limit_lowers_the_frame_rate_and_still_fits()
    {
        var target = clips.Out("tight.mp4");
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = target, Start = 0, End = 4, Kind = ExportKind.FitSize, MaxBytes = 200_000 }, null, default);
        Assert.InRange(new FileInfo(target).Length, 60_000, 200_000);
        using var reader = new MediaReader(target);
        Assert.InRange(reader.Details.FrameRate, 29, 31);
        Assert.InRange(reader.Details.Height, 240, 480);
    }

    [Fact]
    public void Too_long_for_the_limit_says_so() => Assert.Contains("too long", Assert.Throws<MediaException>(() =>
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = clips.Out("never.mp4"), Start = 0, End = 4, Kind = ExportKind.FitSize, MaxBytes = 30_000 }, null, default)).Message);

    [Fact]
    public void Gif_is_made()
    {
        var target = clips.Out("clip.gif");
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = target, Start = 1, End = 3, Kind = ExportKind.Gif, MaxHeight = 180 }, null, default);
        var stats = Measure(target);
        Assert.InRange(stats.Pictures, 28, 31);
    }

    [Fact]
    public void Cancelled_export_leaves_nothing()
    {
        var target = clips.Out("cancelled.mp4");
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => Exporter.Run(
            new ExportOptions { Source = clips.Clip, Target = target, Start = 0, End = 4, Kind = ExportKind.Encode }, new Direct(v => { if (v > 0.2) cancel.Cancel(); }), cancel.Token));
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(clips.Folder, ".*"));
    }

    [Fact]
    public void Source_is_never_overwritten() => Assert.Throws<MediaException>(() =>
        Exporter.Run(new ExportOptions { Source = clips.Clip, Target = clips.Clip, Start = 0, End = 1 }, null, default));

    [Fact]
    public void Thumbnail_is_a_real_picture()
    {
        var still = StillPicture.Grab(clips.Clip, null, 320, 320)!;
        Assert.Equal((320, 180), (still.Width, still.Height));
        Assert.True(still.Pixels.Distinct().Count() > 20);
    }

    [Fact]
    public void Rubbish_gives_a_clear_error()
    {
        var path = clips.Out("rubbish.mp4");
        File.WriteAllBytes(path, new byte[5000]);
        Assert.Contains("Could not", Assert.Throws<MediaException>(() => new MediaReader(path)).Message);
    }

    [Fact]
    public void Missing_capture_reports_instead_of_hanging()
    {
        using var recorder = new Recorder(new RecorderOptions { Capture = "movie=/nowhere.mp4", Video = new VideoSettings(0, 0, 30, 1_000_000), ReplayFolder = clips.Out("b3") });
        Assert.Throws<MediaException>(() => recorder.Start().GetAwaiter().GetResult());
    }

    [Fact]
    public void Capture_that_ends_says_so_and_keeps_the_clip()
    {
        var path = clips.Out("closed.mp4");
        using var recorder = new Recorder(new RecorderOptions { Capture = "testsrc2=size=320x240:rate=30:duration=2,realtime,format=bgra", Video = new VideoSettings(0, 0, 30, 1_000_000), ReplayFolder = clips.Out("b4") });
        var ended = new TaskCompletionSource<Exception?>();
        recorder.Ended += error => ended.TrySetResult(error);
        recorder.Start().GetAwaiter().GetResult();
        recorder.BeginRecording(path);
        Assert.True(ended.Task.Wait(8000));
        Assert.Null(ended.Task.Result);
        recorder.EndRecording().GetAwaiter().GetResult();
        Assert.InRange(Measure(path).LastPicture, 1, 2.1);
    }

    private sealed class Direct(Action<double> each) : IProgress<double> { public void Report(double value) => each(value); }

    // ---- Playback ----

    internal static Picture? WaitPicture(Player player, double seconds = 3)
    {
        var until = Stopwatch.StartNew();
        while (until.Elapsed.TotalSeconds < seconds) { if (player.TakePicture() is { } picture) return picture; Thread.Sleep(2); }
        return null;
    }

    [Fact]
    public void Playback_keeps_time_with_the_sound()
    {
        var output = new ClockedOutput();
        using var player = new Player(clips.Clip, output);
        using (var first = WaitPicture(player)) Assert.InRange(first!.Time, 0, 0.001);
        player.Play();
        var watch = Stopwatch.StartNew();
        var shown = 0; var worst = 0.0;
        while (watch.Elapsed.TotalSeconds < 3)
        {
            using var picture = player.TakePicture();
            if (picture is not null) { shown++; if (watch.Elapsed.TotalSeconds > 0.5) worst = Math.Max(worst, Math.Abs(picture.Time - output.Heard)); }
            Thread.Sleep(2);
        }
        Assert.True(shown > 165, $"only {shown} of 180 pictures");
        Assert.InRange(worst, 0, 0.05);
        player.Pause();
        var here = player.Position;
        Thread.Sleep(100);
        Assert.Equal(here, player.Position, 2);
    }

    [Fact]
    public void Seeking_lands_on_the_frame_asked_for()
    {
        using var player = new Player(clips.Clip, new ClockedOutput());
        WaitPicture(player)?.Dispose();
        foreach (var target in new[] { 2.5, 0.75, 4.0, 1.0 })
        {
            player.Seek(target);
            using var picture = WaitPicture(player);
            Assert.InRange(picture!.Time, target - 0.009, target + 0.017);
            Assert.InRange(player.Position, target - 0.02, target + 0.02);
        }
    }

    [Fact]
    public void Stepping_moves_one_frame()
    {
        using var player = new Player(clips.Clip, new ClockedOutput());
        WaitPicture(player)?.Dispose();
        player.Seek(2);
        double at;
        using (var picture = WaitPicture(player)) at = picture!.Time;
        Thread.Sleep(60);
        player.Step(1);
        using (var picture = WaitPicture(player)) Assert.Equal(at + 1 / 60.0, picture!.Time, 3);
        player.Step(-1);
        using (var picture = WaitPicture(player)) Assert.Equal(at, picture!.Time, 3);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(2)]
    public void Speed_changes_how_fast_it_plays(double speed)
    {
        using var player = new Player(clips.Clip, new ClockedOutput());
        WaitPicture(player)?.Dispose();
        player.Speed = speed;
        player.Play();
        Thread.Sleep(600);
        var start = player.Position;
        Thread.Sleep(1000);
        Assert.InRange(player.Position - start, speed * 0.93, speed * 1.07);
    }

    [Fact]
    public void Playback_ends_and_can_start_again()
    {
        using var player = new Player(clips.Clip, new ClockedOutput());
        WaitPicture(player)?.Dispose();
        player.Seek(player.Duration - 0.5);
        WaitPicture(player)?.Dispose();
        player.Play();
        var watch = Stopwatch.StartNew();
        while (!player.HasEnded && watch.Elapsed.TotalSeconds < 4) { player.TakePicture()?.Dispose(); Thread.Sleep(2); }
        Assert.True(player.HasEnded);
        Assert.False(player.IsPlaying);
        player.Play();
        using var first = WaitPicture(player);
        Assert.InRange(first!.Time, 0, 0.05);
    }
}
