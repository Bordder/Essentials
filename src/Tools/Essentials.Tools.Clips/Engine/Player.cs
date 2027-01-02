using System.Diagnostics;
using System.Globalization;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

/// <summary>Where decoded sound goes. Takes 48 kHz interleaved stereo.</summary>
public interface IAudioOutput : IDisposable
{
    /// <summary>Seconds of sound handed over that have not been heard yet.</summary>
    double Buffered { get; }
    /// <summary>False when there is no working device. The player then runs on its own clock.</summary>
    bool Works { get; }
    bool Paused { set; }
    float Volume { set; }
    void Write(ReadOnlySpan<float> samples);
    void Clear();
}

/// <summary>One picture ready to draw: 32-bit BGRA.</summary>
public sealed unsafe class Picture : IDisposable
{
    internal AVFrame* Frame;
    public double Time { get; internal set; }
    public int Width => Frame->width;
    public int Height => Frame->height;
    public nint Pixels => (nint)Frame->data[0];
    public int Stride => Frame->linesize[0];
    public void Dispose() { fixed (AVFrame** frame = &Frame) ffmpeg.av_frame_free(frame); }
}

/// <summary>
/// Plays a file. One background thread reads and decodes; the page asks for the picture that is
/// due each time the screen refreshes. The sound card is the clock, because ears notice a skip
/// that eyes don't.
/// </summary>
public sealed unsafe class Player : IDisposable
{
    private const double AudioAhead = 0.35;
    private const int PicturesAhead = 4;
    private const int PacketsAhead = 2000;

    private readonly IAudioOutput _output;
    private readonly Action<string> _log;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _gate = new();
    private readonly Queue<Picture> _pictures = new();
    private readonly Queue<nint> _videoPackets = new(), _audioPackets = new();
    private readonly List<SubtitleCue> _cues = [];
    private readonly bool _cuesFromFile;

    private MediaReader _reader;
    private AVFrame* _frame = Ffmpeg.NewFrame();
    private AVFrame* _filtered = Ffmpeg.NewFrame();
    private SwsContext* _scaler;
    private FilterGraph? _audioGraph;
    private (int Rate, int Format, int Channels, double Speed) _audioShape;

    // Shared with the page, under _gate.
    private Request? _request;
    private bool _playing, _quit, _ended;
    private double _speed = 1;
    private double _anchorTime;
    private long _anchorTick = Stopwatch.GetTimestamp();
    private double _audioEnd = double.NaN;
    private double _shown;
    private (int Width, int Height) _size;
    private int? _wantAudio, _wantSubtitle;

    // Only the background thread touches these.
    private bool _fileEnded, _videoEnded, _audioEnded, _sentVideoEnd, _sentAudioEnd;
    private double _skipVideoUntil = double.NegativeInfinity, _skipAudioUntil = double.NegativeInfinity;
    private bool _needPicture = true;
    private long _guessedFrames;

    private sealed record Request(double Time, bool Exact);

    public MediaDetails Details { get; }
    public string? Error { get; private set; }
    public double Duration => Details.Duration;
    public int AudioTrack => _reader.AudioStream;

    public Player(string path, IAudioOutput output, Action<string>? log = null)
    {
        _output = output;
        _log = log ?? (_ => { });
        try { _reader = Open(path); }
        catch { output.Dispose(); throw; }
        Details = _reader.Details;
        if (Subtitles.FindBeside(path) is { } beside)
        {
            try { _cues.AddRange(Subtitles.ParseSrt(File.ReadAllText(beside))); _cuesFromFile = _cues.Count > 0; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        _output.Paused = true;
        _thread = new Thread(Run) { Name = "Clips player", IsBackground = true };
        _thread.Start();
    }

    /// <summary>Large video decodes on the graphics card. Small video is quicker to start and just as smooth without it.</summary>
    private static MediaReader Open(string path)
    {
        var reader = new MediaReader(path);
        if (reader.Details.Width * (long)reader.Details.Height <= 1920 * 1200 || !OperatingSystem.IsWindows()) return reader;
        reader.Dispose();
        try { return new MediaReader(path, preferGpu: true); }
        catch (MediaException) { return new MediaReader(path); }
    }

    // ---- For the page ----

    public bool IsPlaying { get { lock (_gate) return _playing; } }
    public bool HasEnded { get { lock (_gate) return _ended; } }
    public bool HasSidecarSubtitles => _cuesFromFile;

    /// <summary>Where playback is now, in seconds.</summary>
    public double Position { get { lock (_gate) return _request?.Time ?? (_playing || !Details.HasVideo ? ClockLocked() : _shown); } }

    public void Play()
    {
        double? restart = null;
        lock (_gate)
        {
            if (_playing) return;
            if (_ended) restart = 0;
            _playing = true;
            AnchorLocked(_request?.Time ?? (Details.HasVideo ? _shown : ClockLocked()));
        }
        if (restart is { } time) Seek(time);
        _output.Paused = false;
        _wake.Set();
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (!_playing) return;
            AnchorLocked(ClockLocked());
            _playing = false;
        }
        _output.Paused = true;
    }

    /// <summary>Jumps. While someone drags the slider, <paramref name="exact"/> can be false, which lands on the nearest earlier key frame and is quicker.</summary>
    public void Seek(double time, bool exact = true)
    {
        time = Math.Clamp(time, 0, Math.Max(0, Duration > 0 ? Duration - 0.001 : double.MaxValue));
        lock (_gate)
        {
            _request = new Request(time, exact);
            _ended = false;
        }
        _wake.Set();
    }

    /// <summary>Moves one picture forwards or backwards while paused.</summary>
    public void Step(int direction)
    {
        Pause();
        var length = 1 / (Details.FrameRate > 0 ? Details.FrameRate : 30);
        if (direction < 0) { Seek(Math.Max(0, Position - length)); return; }
        lock (_gate)
        {
            if (_pictures.Count == 0) return;
            var picture = _pictures.Peek();
            _stepped = true;
            AnchorLocked(picture.Time);
        }
        _wake.Set();
    }
    private bool _stepped;

    public double Speed
    {
        get { lock (_gate) return _speed; }
        set
        {
            double here;
            lock (_gate)
            {
                if (value == _speed) return;
                here = ClockLocked();
                AnchorLocked(here);
                _speed = value;
            }
            // Sound already stretched for the old speed has to go.
            if (_reader.AudioStream >= 0) Seek(Position);
        }
    }

    public float Volume { set => _output.Volume = value; }

    public void SelectAudio(int stream) { var here = Position; lock (_gate) _wantAudio = stream; Seek(here); }
    /// <summary>Null turns subtitles inside the file off.</summary>
    public void SelectSubtitles(int? stream) { var here = Position; lock (_gate) _wantSubtitle = stream ?? -1; Seek(here); }

    public string? SubtitleAt(double time)
    {
        lock (_gate)
        {
            var lines = _cues.Where(cue => cue.Start <= time && time < cue.End).Select(cue => cue.Text).Distinct().ToArray();
            return lines.Length == 0 ? null : string.Join('\n', lines);
        }
    }

    /// <summary>The largest size worth converting to, in real pixels. Pictures are never enlarged.</summary>
    public void SetViewSize(int width, int height)
    {
        lock (_gate) _size = (width, height);
    }

    /// <summary>
    /// The picture that is due, or null when the last one is still right. The caller disposes it.
    /// Pictures that are too late are thrown away so that video catches up with the sound.
    /// </summary>
    public Picture? TakePicture()
    {
        Picture? due = null;
        lock (_gate)
        {
            if (_request is not null) return null;
            var now = _playing || _stepped ? ClockLocked() : double.NaN;
            while (_pictures.TryPeek(out var next) && (_needShow || next.Time <= now + 0.002))
            {
                due?.Dispose();
                due = _pictures.Dequeue();
                _shown = due.Time;
                if (_needShow || _stepped) { _needShow = _stepped = false; break; }
            }
        }
        if (due is not null) _wake.Set();
        return due;
    }
    private bool _needShow = true;

    private double ClockLocked()
    {
        if (!_playing) return _anchorTime;
        var time = _anchorTime + Stopwatch.GetElapsedTime(_anchorTick).TotalSeconds * _speed;
        return Duration > 0 ? Math.Min(time, Duration) : time;
    }

    private void AnchorLocked(double time)
    {
        _anchorTime = time;
        _anchorTick = Stopwatch.GetTimestamp();
    }

    // ---- Background thread ----

    private void Run()
    {
        try
        {
            while (true)
            {
                Request? request;
                lock (_gate)
                {
                    if (_quit) return;
                    request = _request;
                }
                try
                {
                    if (request is not null) Jump(request);
                    else if (!Advance()) _wake.WaitOne(8);
                    FollowSound();
                }
                catch (MediaException error) when (_reader.UsesGpu)
                {
                    _log($"The graphics card could not decode this, so the processor takes over: {error.Message}");
                    var here = Position;
                    DropEverything();
                    _reader.Dispose();
                    _reader = new MediaReader(Details.Path);
                    Seek(here);
                }
            }
        }
        catch (Exception error)
        {
            _log($"Playback stopped: {error}");
            Error = error is MediaException ? error.Message : "This file could not be played.";
            lock (_gate) { _playing = false; _ended = true; }
        }
    }

    private void Jump(Request request)
    {
        lock (_gate)
        {
            if (_wantAudio is { } audio && audio != _reader.AudioStream) _reader.SelectAudio(audio);
            if (_wantSubtitle is { } subtitle) { _reader.SubtitleStream = subtitle; if (!_cuesFromFile || subtitle >= 0) _cues.Clear(); }
            _wantAudio = _wantSubtitle = null;
        }
        DropEverything();
        _output.Clear();
        _reader.Seek(request.Time);
        // Half a frame of slack, so that asking for a frame's own time returns that frame.
        var slack = Details.FrameRate > 0 ? 0.5 / Details.FrameRate : 0.005;
        _skipVideoUntil = request.Exact ? request.Time - slack : double.NegativeInfinity;
        _skipAudioUntil = request.Exact || !Details.HasVideo ? request.Time : double.NegativeInfinity;
        _needPicture = Details.HasVideo;

        // Get the picture before clearing the request, so that the slider does not jump back meanwhile.
        while (_needPicture && !_videoEnded)
        {
            lock (_gate) if (_quit || !ReferenceEquals(_request, request)) return;
            if (!NextPicture()) break;
        }
        lock (_gate)
        {
            if (!ReferenceEquals(_request, request)) return;
            _request = null;
            _needShow = true;
            var landed = _pictures.TryPeek(out var first) ? first.Time : request.Time;
            if (!request.Exact) _skipAudioUntil = landed;
            _shown = landed;
            AnchorLocked(request.Exact ? request.Time : landed);
        }
    }

    /// <summary>Does one piece of work. False when there is nothing to do right now.</summary>
    private bool Advance()
    {
        bool wantPicture, playing;
        lock (_gate)
        {
            wantPicture = Details.HasVideo && !_videoEnded && _pictures.Count < PicturesAhead;
            playing = _playing;
        }
        var wantSound = _reader.AudioStream >= 0 && !_audioEnded && _output.Works && _output.Buffered < AudioAhead;
        if (wantSound && NextSound()) return true;
        if (wantPicture && NextPicture()) return true;

        var soundDone = _reader.AudioStream < 0 || _audioEnded || !_output.Works && _fileEnded;
        if (!playing || !_fileEnded || !soundDone || Details.HasVideo && !_videoEnded) return false;
        lock (_gate)
        {
            var left = _pictures.Count > 0 || _output.Works && _reader.AudioStream >= 0 && _output.Buffered > 0.02;
            if (!Details.HasVideo && !_output.Works) left = ClockLocked() < Duration - 0.01;
            if (left || _request is not null) return false;
            AnchorLocked(Duration > 0 ? Duration : ClockLocked());
            _playing = false;
            _ended = true;
        }
        _output.Paused = true;
        return false;
    }

    /// <summary>Nudges the clock towards what is being heard. Small steps, so that motion stays even.</summary>
    private void FollowSound()
    {
        lock (_gate)
        {
            if (!_playing || _request is not null || double.IsNaN(_audioEnd) || !_output.Works) return;
            var buffered = _output.Buffered;
            if (buffered <= 0) return;
            var heard = _audioEnd - buffered * _speed;
            var clock = ClockLocked();
            var error = heard - clock;
            if (Math.Abs(error) > 0.08) AnchorLocked(heard);
            else if (Math.Abs(error) > 0.004) AnchorLocked(clock + error * 0.05);
        }
    }

    /// <summary>Reads until there is a packet of this kind, keeping others for later.</summary>
    private AVPacket* NextPacket(Queue<nint> from, int stream)
    {
        while (from.Count == 0 && !_fileEnded)
        {
            var packet = _reader.ReadPacket();
            if (packet is null) { _fileEnded = true; break; }
            if (packet->stream_index == _reader.SubtitleStream)
            {
                if (_reader.DecodeSubtitle(packet) is { } cue) lock (_gate) if (!_cues.Contains(cue)) _cues.Add(cue);
                ffmpeg.av_packet_free(&packet);
            }
            else if (packet->stream_index == _reader.VideoStream) _videoPackets.Enqueue((nint)packet);
            else if (packet->stream_index == _reader.AudioStream && _output.Works) _audioPackets.Enqueue((nint)packet);
            else ffmpeg.av_packet_free(&packet);

            // A track that stops early must not make the other one pile up without limit.
            if (_videoPackets.Count + _audioPackets.Count > PacketsAhead && packet is not null && packet->stream_index != stream) break;
        }
        return from.TryDequeue(out var next) ? (AVPacket*)next : null;
    }

    private bool NextPicture()
    {
        var stream = _reader.VideoStream;
        while (true)
        {
            if (_reader.Receive(stream, _frame, out var ended))
            {
                var time = _reader.Time(_frame, stream);
                if (double.IsNaN(time)) time = _guessedFrames / (Details.FrameRate > 0 ? Details.FrameRate : 25);
                _guessedFrames = (long)(time * (Details.FrameRate > 0 ? Details.FrameRate : 25)) + 1;
                if (time < _skipVideoUntil) { KeepAsLast(time); return true; }
                _skipVideoUntil = double.NegativeInfinity;
                AddPicture(_frame, time);
                return true;
            }
            if (ended)
            {
                _videoEnded = true;
                // Jumped past the last picture: show the last one there was.
                if (_needPicture && _last is not null && _last->width > 0) AddPicture(_last, _lastTime);
                return true;
            }
            var packet = NextPacket(_videoPackets, stream);
            if (packet is null)
            {
                if (!_fileEnded) return false;
                if (_sentVideoEnd) { _videoEnded = true; return true; }
                _sentVideoEnd = true;
                _reader.Send(stream, null);
                continue;
            }
            _reader.Send(stream, packet);
            ffmpeg.av_packet_free(&packet);
        }
    }

    private AVFrame* _last;
    private double _lastTime;

    private void KeepAsLast(double time)
    {
        if (_last is null) _last = ffmpeg.av_frame_alloc();
        ffmpeg.av_frame_unref(_last);
        ffmpeg.av_frame_ref(_last, _frame);
        _lastTime = time;
    }

    private void AddPicture(AVFrame* frame, double time)
    {
        (int Width, int Height) box;
        lock (_gate) box = _size;
        var (width, height) = ClipMath.Fit(Details.Width, Details.Height, box.Width, box.Height, Details.Rotation);
        var target = ffmpeg.av_frame_alloc();
        target->format = (int)AVPixelFormat.AV_PIX_FMT_BGRA;
        target->width = width;
        target->height = height;
        target->color_range = AVColorRange.AVCOL_RANGE_JPEG;
        target->colorspace = AVColorSpace.AVCOL_SPC_RGB;
        Ffmpeg.Check(ffmpeg.av_frame_get_buffer(target, 0), "Out of memory");
        if (_scaler is null)
        {
            _scaler = ffmpeg.sws_alloc_context();
            _scaler->threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
            _scaler->flags = (uint)SwsFlags.SWS_BICUBIC;
        }
        // Untagged HD video is BT.709 by convention; FFmpeg would assume the older matrix and shift the colours.
        if (frame->colorspace == AVColorSpace.AVCOL_SPC_UNSPECIFIED && frame->height > 576) frame->colorspace = AVColorSpace.AVCOL_SPC_BT709;
        target->color_primaries = frame->color_primaries;
        target->color_trc = frame->color_trc;
        var result = ffmpeg.sws_scale_frame(_scaler, target, frame);
        if (result < 0)
        {
            ffmpeg.av_frame_free(&target);
            Ffmpeg.Check(result, "Could not convert the picture");
        }
        lock (_gate) _pictures.Enqueue(new Picture { Frame = target, Time = time });
        _needPicture = false;
    }

    private bool NextSound()
    {
        var stream = _reader.AudioStream;
        while (true)
        {
            if (_reader.Receive(stream, _frame, out var ended)) { AddSound(_frame, _reader.Time(_frame, stream)); return true; }
            if (ended) { _audioEnded = true; return true; }
            var packet = NextPacket(_audioPackets, stream);
            if (packet is null)
            {
                if (!_fileEnded) return false;
                if (_sentAudioEnd) { _audioEnded = true; return true; }
                _sentAudioEnd = true;
                _reader.Send(stream, null);
                continue;
            }
            _reader.Send(stream, packet);
            ffmpeg.av_packet_free(&packet);
        }
    }

    private void AddSound(AVFrame* frame, double time)
    {
        var length = frame->nb_samples / (double)Math.Max(1, frame->sample_rate);
        if (double.IsNaN(time)) time = double.IsNaN(_audioEnd) ? 0 : _audioEnd;
        if (time + length <= _skipAudioUntil) return;

        double speed;
        lock (_gate) speed = _speed;
        var shape = (frame->sample_rate, frame->format, frame->ch_layout.nb_channels, speed);
        if (_audioGraph is null || shape != _audioShape)
        {
            _audioGraph?.Dispose();
            var tempo = speed == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $"atempo={speed},");
            _audioGraph = FilterGraph.ForAudio(frame, _reader.TimeBase(_reader.AudioStream), $"{tempo}aresample={AudioEncoder.Rate},aformat=sample_fmts=flt:channel_layouts=stereo");
            _audioShape = shape;
        }
        _audioGraph.Push(frame);
        while (_audioGraph.Pull(_filtered, out _))
        {
            var samples = new ReadOnlySpan<float>(_filtered->data[0], _filtered->nb_samples * 2);
            // Start exactly where the picture starts, not at the edge of a block.
            var early = double.IsNaN(_audioEnd) ? _skipAudioUntil - time : 0;
            if (early > 0)
            {
                var drop = Math.Min(_filtered->nb_samples, (int)(early / speed * AudioEncoder.Rate));
                samples = samples[(drop * 2)..];
                time += early;
            }
            _output.Write(samples);
            lock (_gate) _audioEnd = (double.IsNaN(_audioEnd) ? time : _audioEnd) + samples.Length / 2.0 / AudioEncoder.Rate * speed;
        }
        // The stretcher holds some sound back, so its own count drifts from the file's clock. Gaps in the file do the same.
        lock (_gate) if (speed == 1 && !double.IsNaN(_audioEnd) && Math.Abs(time + length - _audioEnd) > 0.1) _audioEnd = time + length;
    }

    private void DropEverything()
    {
        lock (_gate)
        {
            while (_pictures.TryDequeue(out var picture)) picture.Dispose();
            _audioEnd = double.NaN;
        }
        foreach (var queue in new[] { _videoPackets, _audioPackets })
            while (queue.TryDequeue(out var known)) { var packet = (AVPacket*)known; ffmpeg.av_packet_free(&packet); }
        _audioGraph?.Dispose();
        _audioGraph = null;
        if (_last is not null) ffmpeg.av_frame_unref(_last);
        _fileEnded = _videoEnded = _audioEnded = _sentVideoEnd = _sentAudioEnd = false;
    }

    public void Dispose()
    {
        lock (_gate) _quit = true;
        _wake.Set();
        _thread.Join();
        DropEverything();
        _output.Dispose();
        _reader.Dispose();
        var scaler = _scaler; ffmpeg.sws_free_context(&scaler);
        foreach (var known in new[] { (nint)_frame, (nint)_filtered, (nint)_last }) { var frame = (AVFrame*)known; ffmpeg.av_frame_free(&frame); }
        _frame = _filtered = _last = null;
        _wake.Dispose();
    }
}
