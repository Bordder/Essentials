using System.Collections.Concurrent;
using System.Diagnostics;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

/// <summary>A sound source. It calls <see cref="AudioLane.Write"/> with times from <see cref="Recorder.Now"/>.</summary>
public interface IAudioInput : IDisposable
{
    void Start(AudioLane lane, Func<long, double> clock);
}

public sealed record RecorderOptions
{
    /// <summary>FFmpeg filter chain that makes the frames.</summary>
    public required string Capture { get; init; }
    public required VideoSettings Video { get; init; }
    public VideoCodec Codec { get; init; }
    public IAudioInput? Computer { get; init; }
    public IAudioInput? Microphone { get; init; }
    public double ComputerGain { get; init; } = 1;
    public double MicrophoneGain { get; init; } = 1;
    /// <summary>Adds the computer and the microphone again as tracks of their own, for editing.</summary>
    public bool SeparateTracks { get; init; }
    /// <summary>How much to keep for <see cref="Recorder.SaveReplay"/>. Zero keeps nothing.</summary>
    public double ReplaySeconds { get; init; }
    public required string ReplayFolder { get; init; }
    /// <summary>How many bytes of that may stay in memory. The rest goes to files in the folder.</summary>
    public long ReplayMemory { get; init; } = PacketStore.UsualMemory;
    public Action<string> Log { get; init; } = _ => { };
}

/// <summary>
/// Captures and encodes once, and can feed two things from it: a clip being recorded and the
/// rolling buffer. Three threads: frames in, sound in, and packets out to the disk.
/// </summary>
public sealed unsafe partial class Recorder : IDisposable
{
    private const double AudioDelay = 0.2; // sound cards deliver late, so mix a little behind
    private const int MixFrames = 480;

    private readonly RecorderOptions _options;
    private readonly long _epoch = Stopwatch.GetTimestamp();
    private readonly BlockingCollection<Action> _output = [];
    private readonly List<TrackFormat> _tracks = [];
    private readonly List<AudioEncoder> _audio = [];
    private readonly Thread _videoThread, _audioThread, _outputThread;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private volatile bool _stopping;
    private volatile bool _wantKey;
    private long _framesWritten, _framesRepeated;
    private PacketStore? _store;
    private Recording? _recording;
    private int _disposed;

    public AudioLane ComputerLane { get; }
    public AudioLane MicrophoneLane { get; }
    public string EncoderLabel { get; private set; } = "";
    public bool HasReplay => _options.ReplaySeconds > 0;
    /// <summary>Changes how much is kept, without losing what there is.</summary>
    public double ReplaySeconds { set => Post(() => { if (_store is not null) _store.Seconds = value; }); }

    /// <summary>Raised once from a background thread when capture stops by itself. Null means the window was closed.</summary>
    public event Action<Exception?>? Ended;

    private sealed class Recording(string path)
    {
        public string Path => path;
        public ClipWriter? Writer;
        public double Start;
        public Exception? Error;
        public readonly TaskCompletionSource<string> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public Recorder(RecorderOptions options)
    {
        _options = options;
        ComputerLane = new AudioLane(options.ComputerGain);
        MicrophoneLane = new AudioLane(options.MicrophoneGain);
        _videoThread = NewThread("Clips video", VideoLoop);
        _audioThread = NewThread("Clips sound", AudioLoop);
        _outputThread = NewThread("Clips disk", OutputLoop);
        _videoThread.Priority = ThreadPriority.AboveNormal;
        _audioThread.Priority = ThreadPriority.AboveNormal;
    }

    private static Thread NewThread(string name, Action body) => new(() => body()) { Name = name, IsBackground = true };

    /// <summary>Seconds since this recorder was made. Everything is timed against this.</summary>
    public double Now => At(Stopwatch.GetTimestamp());
    private double At(long timestamp) => (timestamp - _epoch) / (double)Stopwatch.Frequency;

    public (long Written, long Repeated) Frames => (Interlocked.Read(ref _framesWritten), Interlocked.Read(ref _framesRepeated));

    /// <summary>Completes once frames are really being encoded, or fails with the reason they are not.</summary>
    public Task Start()
    {
        _videoThread.Start();
        return _ready.Task;
    }

    // ---- Frames ----

    private void VideoLoop()
    {
        AVFrame* frame = null, last = null;
        Exception? failure = null;
        FilterGraph? graph = null;
        VideoEncoder? encoder = null;
        try
        {
            Ffmpeg.Load();
            graph = FilterGraph.FromSource(_options.Capture);
            frame = ffmpeg.av_frame_alloc();
            if (!graph.Pull(frame, out _)) throw new MediaException("Windows did not deliver any picture for that screen or window.");
            var settings = _options.Video with
            {
                Width = _options.Video.Width > 0 ? _options.Video.Width : frame->width & ~1,
                Height = _options.Video.Height > 0 ? _options.Video.Height : frame->height & ~1,
            };
            encoder = VideoEncoder.Open(EncoderChoice.For(_options.Codec, frame->hw_frames_ctx is not null), settings, frame, _options.Log);
            EncoderLabel = encoder.Choice.Label;
            _options.Log($"Encoding with {encoder.Choice.Name}{(encoder.Choice.OnGpu ? " on the graphics card" : "")}, {settings}");

            _tracks.Add(new TrackFormat(encoder.Codec, "Video"));
            OpenAudio();
            if (HasReplay) _store = new PacketStore(_options.ReplayFolder, _tracks, _options.ReplaySeconds, _options.ReplayMemory);
            _outputThread.Start();
            _audioThread.Start();

            var pacer = new FramePacer(settings.Fps);
            last = ffmpeg.av_frame_clone(frame);
            var origin = Now;
            var offset = (long)Math.Round(origin * settings.Fps);
            _wantKey = true;
            _ready.TrySetResult();

            while (!_stopping)
            {
                if (!graph.Pull(frame, out var ended))
                {
                    if (ended) break;
                    continue;
                }
                // The capture hands out the very same picture again while the screen stays still.
                var isRepeat = frame->hw_frames_ctx is not null && frame->data[0] == last->data[0] && frame->data[1] == last->data[1];
                var slots = pacer.Next(Now - origin, isRepeat);
                for (var i = 0; i < slots.Fill; i++) Encode(encoder, last, offset + slots.First + i);
                Interlocked.Add(ref _framesRepeated, slots.Fill);
                if (slots.Use) Encode(encoder, frame, offset + slots.First + slots.Fill);
                if (!isRepeat)
                {
                    ffmpeg.av_frame_unref(last);
                    ffmpeg.av_frame_ref(last, frame);
                }
            }
        }
        catch (Exception error)
        {
            failure = error;
            _options.Log($"Capture stopped: {error.Message}. {Ffmpeg.RecentLog}");
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_frame_free(&last);
            encoder?.Dispose();
            graph?.Dispose();
        }
        if (_ready.TrySetException(failure ?? new MediaException("Capture ended before it began."))) return;
        if (!_stopping) Ended?.Invoke(failure);
    }

    private void Encode(VideoEncoder encoder, AVFrame* frame, long slot)
    {
        var key = _wantKey;
        _wantKey = false;
        encoder.Encode(frame, slot, key, packet => Queue(0, packet));
        Interlocked.Increment(ref _framesWritten);
    }

    // ---- Sound ----

    private void OpenAudio()
    {
        var both = _options.Computer is not null && _options.Microphone is not null;
        if (_options.Computer is null && _options.Microphone is null) return;
        AddAudio(both ? "Everything" : _options.Computer is not null ? "Computer" : "Microphone");
        if (both && _options.SeparateTracks) { AddAudio("Computer"); AddAudio("Microphone"); }

        void AddAudio(string title)
        {
            var encoder = new AudioEncoder();
            _audio.Add(encoder);
            _tracks.Add(new TrackFormat(encoder.Codec, title));
        }
    }

    private void AudioLoop()
    {
        if (_audio.Count == 0) return;
        try
        {
            _options.Computer?.Start(ComputerLane, At);
            _options.Microphone?.Start(MicrophoneLane, At);

            float[] computer = new float[MixFrames * 2], microphone = new float[MixFrames * 2], mix = new float[MixFrames * 2];
            // The encoder counts samples from zero, so remember where zero is on the clock.
            var start = (long)(Now * AudioEncoder.Rate);
            var position = start;
            while (!_stopping)
            {
                var due = (long)((Now - AudioDelay) * AudioEncoder.Rate);
                // After the PC slept, this catches up with silence so that sound and picture stay together.
                if (position + MixFrames > due) { Thread.Sleep(5); continue; }
                ComputerLane.Read(position, computer);
                MicrophoneLane.Read(position, microphone);
                AudioLane.Mix(computer, microphone, mix);
                for (var i = 0; i < _audio.Count; i++)
                {
                    var track = i + 1;
                    _audio[i].Encode(i switch { 0 => mix, 1 => computer, _ => microphone }, packet =>
                    {
                        packet->pts += start;
                        packet->dts += start;
                        Queue(track, packet);
                    });
                }
                position += MixFrames;
            }
        }
        catch (Exception error)
        {
            // The picture is worth keeping even when the sound breaks.
            _options.Log($"Sound stopped: {error}");
        }
    }

    // ---- Packets out ----

    private bool Post(Action action)
    {
        try { _output.Add(action); return true; }
        catch (InvalidOperationException) { return false; }
    }

    private void Queue(int track, AVPacket* packet)
    {
        var mine = (nint)ffmpeg.av_packet_clone(packet);
        if (!Post(() => Deliver(track, (AVPacket*)mine)))
        {
            var unused = (AVPacket*)mine;
            ffmpeg.av_packet_free(&unused);
        }
    }

    private void OutputLoop()
    {
        foreach (var action in _output.GetConsumingEnumerable()) action();
        FinishRecording(null);
        _store?.Dispose();
        foreach (var track in _tracks) track.Dispose();
    }

    private void Deliver(int track, AVPacket* packet)
    {
        try
        {
            _store?.Add(track, packet);
            WriteToRecording(track, packet);
        }
        catch (Exception error)
        {
            _options.Log($"Could not keep a packet: {error.Message}");
            if (_store is not null) { _store.Dispose(); _store = null; }
            Ended?.Invoke(new MediaException($"Could not write to the disk: {error.Message}"));
        }
        finally
        {
            ffmpeg.av_packet_free(&packet);
        }
    }

    private void WriteToRecording(int track, AVPacket* packet)
    {
        if (_recording is not { Error: null } recording) return;
        try
        {
            var time = Ffmpeg.Seconds(packet->pts, _tracks[track].TimeBase);
            if (recording.Writer is null)
            {
                if (track != 0 || (packet->flags & ffmpeg.AV_PKT_FLAG_KEY) == 0) return;
                recording.Writer = new ClipWriter(recording.Path, _tracks, survivesCrash: true);
                recording.Start = time;
            }
            if (time < recording.Start) return;
            var timeBase = _tracks[track].TimeBase;
            var shift = (long)Math.Round(recording.Start * timeBase.den / timeBase.num);
            packet->pts -= shift;
            packet->dts -= shift;
            recording.Writer.Write(track, packet);
        }
        catch (MediaException error)
        {
            // Most likely a full disk. Close what there is and say so.
            recording.Error = error;
            Ended?.Invoke(error);
        }
    }

    private void FinishRecording(TaskCompletionSource<string>? result)
    {
        var recording = _recording;
        _recording = null;
        try
        {
            if (recording?.Writer is null) throw new MediaException("Nothing was recorded.");
            recording.Writer.Finish();
            result?.TrySetResult(recording.Path);
        }
        catch (Exception error)
        {
            result?.TrySetException(recording?.Error ?? error);
        }
        finally
        {
            recording?.Writer?.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopping = true;
        if (_videoThread.IsAlive && _videoThread != Thread.CurrentThread) _videoThread.Join(TimeSpan.FromSeconds(5));
        if (_audioThread.IsAlive) _audioThread.Join(TimeSpan.FromSeconds(2));
        _options.Computer?.Dispose();
        _options.Microphone?.Dispose();
        _output.CompleteAdding();
        if (_outputThread.IsAlive && _outputThread != Thread.CurrentThread) _outputThread.Join(TimeSpan.FromSeconds(15));
        foreach (var encoder in _audio) encoder.Dispose();
    }
}
