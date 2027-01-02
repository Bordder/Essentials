using System.Globalization;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

public enum VideoCodec { H264, Hevc, Av1 }

/// <summary>One way to encode: which FFmpeg encoder, and whether it takes frames that stay on the graphics card.</summary>
public sealed record EncoderChoice(string Name, string Label, bool OnGpu, (string, string)[] Options)
{
    /// <summary>Best first. Everything after the graphics cards' own encoders is slower.</summary>
    public static IEnumerable<EncoderChoice> For(VideoCodec codec, bool gpuFrames)
    {
        var suffix = codec switch { VideoCodec.Hevc => "hevc", VideoCodec.Av1 => "av1", _ => "h264" };
        (string, string)[] nvidia = [("preset", "p5"), ("tune", "hq"), ("rc", "vbr"), ("spatial-aq", "1"), ("forced-idr", "1"), ("rc-lookahead", "0")];
        (string, string)[] amd = [("usage", "transcoding"), ("quality", "balanced"), ("rc", "vbr_peak"), ("forced_idr", "1")];
        if (gpuFrames)
        {
            yield return new($"{suffix}_nvenc", "NVIDIA", true, nvidia);
            yield return new($"{suffix}_amf", "AMD", true, amd);
        }
        yield return new($"{suffix}_nvenc", "NVIDIA", false, nvidia);
        yield return new($"{suffix}_amf", "AMD", false, amd);
        yield return new($"{suffix}_qsv", "Intel", false, [("preset", "medium"), ("forced_idr", "1"), ("async_depth", "4")]);
        yield return new($"{suffix}_mf", "Windows", false, [("hw_encoding", "1"), ("rate_control", "pc_vbr")]);
        if (codec != VideoCodec.H264) yield break;
        yield return new("h264_mf", "processor", false, [("rate_control", "pc_vbr")]);
        yield return new("libopenh264", "processor", false, [("rc_mode", "bitrate"), ("allow_skip_frames", "0")]);
    }
}

public sealed record VideoSettings(int Width, int Height, int Fps, long BitRate)
{
    /// <summary>Key frames are large. A clip made to fit a size has fewer, which leaves more for the picture.</summary>
    public int KeySeconds { get; init; } = 1;
}

/// <summary>Turns frames into packets. Packets are handed out as they come and freed right after.</summary>
public unsafe delegate void PacketHandler(AVPacket* packet);

public sealed unsafe class VideoEncoder : IDisposable
{
    private AVCodecContext* _codec;
    private AVPacket* _packet;
    private AVFrame* _converted;
    private SwsContext* _scaler;

    public EncoderChoice Choice { get; }
    public AVCodecContext* Codec => _codec;

    private VideoEncoder(EncoderChoice choice, VideoSettings settings, AVFrame* like)
    {
        Choice = choice;
        try
        {
            var encoder = Ffmpeg.Check(ffmpeg.avcodec_find_encoder_by_name(choice.Name), choice.Name);
            _codec = ffmpeg.avcodec_alloc_context3(encoder);
            _codec->width = settings.Width;
            _codec->height = settings.Height;
            _codec->time_base = Ffmpeg.Rational(1, settings.Fps);
            _codec->framerate = Ffmpeg.Rational(settings.Fps, 1);
            _codec->pkt_timebase = _codec->time_base;
            _codec->sample_aspect_ratio = Ffmpeg.Rational(1, 1);
            // A key frame every second: clips can be cut there without encoding again, and seeking is quick.
            _codec->gop_size = settings.Fps * settings.KeySeconds;
            _codec->max_b_frames = 0;
            _codec->bit_rate = settings.BitRate;
            _codec->rc_max_rate = settings.BitRate * 3 / 2;
            _codec->rc_buffer_size = (int)Math.Min(int.MaxValue, settings.BitRate * 3 / 2);
            _codec->color_range = AVColorRange.AVCOL_RANGE_MPEG;
            _codec->colorspace = AVColorSpace.AVCOL_SPC_BT709;
            _codec->color_primaries = AVColorPrimaries.AVCOL_PRI_BT709;
            _codec->color_trc = AVColorTransferCharacteristic.AVCOL_TRC_BT709;
            _codec->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
            if (choice.Name.StartsWith("hevc", StringComparison.Ordinal)) _codec->codec_tag = 0x31637668; // "hvc1", so Apple devices play it
            if (choice.OnGpu)
            {
                _codec->pix_fmt = (AVPixelFormat)like->format;
                _codec->hw_frames_ctx = ffmpeg.av_buffer_ref(like->hw_frames_ctx);
            }
            else
            {
                _codec->pix_fmt = choice.Name == "libopenh264" ? AVPixelFormat.AV_PIX_FMT_YUV420P : AVPixelFormat.AV_PIX_FMT_NV12;
            }
            Ffmpeg.SetOptions(_codec, choice.Options);
            Ffmpeg.Check(ffmpeg.avcodec_open2(_codec, encoder, null), $"Could not start the {choice.Label} encoder");
            _packet = ffmpeg.av_packet_alloc();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Finds the first encoder that really works by encoding one frame with it. Drivers often open
    /// an encoder happily and only fail on the first frame.
    /// </summary>
    public static VideoEncoder Open(IEnumerable<EncoderChoice> choices, VideoSettings settings, AVFrame* sample, Action<string> log)
    {
        var problems = new List<string>();
        foreach (var choice in choices)
        {
            try
            {
                using (var trial = new VideoEncoder(choice, settings, sample))
                {
                    var made = 0;
                    trial.Encode(sample, 0, false, _ => made++);
                    trial.Encode(null, 0, false, _ => made++);
                    if (made == 0) throw new MediaException("it produced nothing");
                }
                return new VideoEncoder(choice, settings, sample);
            }
            catch (MediaException error)
            {
                problems.Add($"{choice.Name}{(choice.OnGpu ? " (direct)" : "")}: {error.Message}");
            }
        }
        log("No encoder worked. " + string.Join("; ", problems));
        if (settings.Width > 4096 && problems.Any(problem => problem.StartsWith("h264", StringComparison.Ordinal)))
            throw new MediaException($"H.264 stops at 4096 pixels wide and this is {settings.Width}. Choose HEVC, or a smaller size such as 1080p.");
        throw new MediaException("No video encoder on this PC accepted these settings. Try H.264, or a smaller size or frame rate.");
    }

    public void Encode(AVFrame* frame, long pts, bool key, PacketHandler handler)
    {
        AVFrame* input = null;
        if (frame is not null)
        {
            input = Choice.OnGpu ? ffmpeg.av_frame_clone(frame) : Convert(frame);
            input->pts = pts;
            input->duration = 1;
            input->pict_type = key ? AVPictureType.AV_PICTURE_TYPE_I : AVPictureType.AV_PICTURE_TYPE_NONE;
        }
        try
        {
            var result = ffmpeg.avcodec_send_frame(_codec, input);
            if (result == Ffmpeg.Again)
            {
                Drain(handler);
                result = ffmpeg.avcodec_send_frame(_codec, input);
            }
            Ffmpeg.Check(result, "Could not encode the video");
        }
        finally
        {
            ffmpeg.av_frame_free(&input);
        }
        Drain(handler);
    }

    private void Drain(PacketHandler handler)
    {
        while (true)
        {
            var result = ffmpeg.avcodec_receive_packet(_codec, _packet);
            if (result == Ffmpeg.Again || result == Ffmpeg.EndOfFile) return;
            Ffmpeg.Check(result, "Could not encode the video");
            if (_packet->duration <= 0) _packet->duration = 1;
            handler(_packet);
            ffmpeg.av_packet_unref(_packet);
        }
    }

    /// <summary>Copies a frame out of the graphics card if needed, and changes its colours and size to what the encoder takes.</summary>
    private AVFrame* Convert(AVFrame* frame)
    {
        AVFrame* downloaded = null;
        try
        {
            if (frame->hw_frames_ctx is not null)
            {
                downloaded = ffmpeg.av_frame_alloc();
                Ffmpeg.Check(ffmpeg.av_hwframe_transfer_data(downloaded, frame, 0), "Could not copy a frame from the graphics card");
                ffmpeg.av_frame_copy_props(downloaded, frame);
                frame = downloaded;
            }
            if (_scaler is null)
            {
                _scaler = ffmpeg.sws_alloc_context();
                _scaler->threads = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
                _scaler->flags = (uint)SwsFlags.SWS_BILINEAR;
            }
            // A fresh reference each time: the encoder may still be reading the last few frames.
            if (_converted is null) _converted = ffmpeg.av_frame_alloc();
            ffmpeg.av_frame_unref(_converted);
            _converted->format = (int)_codec->pix_fmt;
            _converted->width = _codec->width;
            _converted->height = _codec->height;
            _converted->color_range = _codec->color_range;
            _converted->colorspace = _codec->colorspace;
            _converted->color_primaries = _codec->color_primaries;
            _converted->color_trc = _codec->color_trc;
            Ffmpeg.Check(ffmpeg.av_frame_get_buffer(_converted, 0), "Out of memory");
            // Only the matrix and range should change. Different transfer tags would make it recolour the picture.
            var source = ffmpeg.av_frame_clone(frame);
            source->color_primaries = _converted->color_primaries;
            source->color_trc = _converted->color_trc;
            var result = ffmpeg.sws_scale_frame(_scaler, _converted, source);
            ffmpeg.av_frame_free(&source);
            Ffmpeg.Check(result, "Could not convert a frame");
            return ffmpeg.av_frame_clone(_converted);
        }
        finally
        {
            ffmpeg.av_frame_free(&downloaded);
        }
    }

    public void Dispose()
    {
        var codec = _codec; ffmpeg.avcodec_free_context(&codec); _codec = null;
        var packet = _packet; ffmpeg.av_packet_free(&packet); _packet = null;
        var frame = _converted; ffmpeg.av_frame_free(&frame); _converted = null;
        var scaler = _scaler; ffmpeg.sws_free_context(&scaler); _scaler = null;
    }
}

/// <summary>AAC from 48 kHz stereo floats.</summary>
public sealed unsafe class AudioEncoder : IDisposable
{
    public const int Rate = 48000;

    private AVCodecContext* _codec;
    private AVPacket* _packet;
    private readonly float[] _pending;
    private int _filled;
    private long _position;

    public AVCodecContext* Codec => _codec;

    public AudioEncoder(long bitRate = 192_000)
    {
        var encoder = Ffmpeg.Check(ffmpeg.avcodec_find_encoder_by_name("aac"), "AAC");
        _codec = ffmpeg.avcodec_alloc_context3(encoder);
        _codec->sample_rate = Rate;
        _codec->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLTP;
        _codec->bit_rate = bitRate;
        _codec->time_base = Ffmpeg.Rational(1, Rate);
        _codec->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
        ffmpeg.av_channel_layout_default(&_codec->ch_layout, 2);
        Ffmpeg.Check(ffmpeg.avcodec_open2(_codec, encoder, null), "Could not start the sound encoder");
        _packet = ffmpeg.av_packet_alloc();
        _pending = new float[_codec->frame_size * 2];
    }

    /// <summary>Interleaved stereo. The first call decides where the track starts.</summary>
    public void Encode(ReadOnlySpan<float> samples, PacketHandler handler)
    {
        while (samples.Length > 0)
        {
            var take = Math.Min(samples.Length, _pending.Length - _filled);
            samples[..take].CopyTo(_pending.AsSpan(_filled));
            samples = samples[take..];
            _filled += take;
            if (_filled == _pending.Length) SendPending(handler);
        }
    }

    public void Finish(PacketHandler handler)
    {
        if (_filled > 0)
        {
            Array.Clear(_pending, _filled, _pending.Length - _filled);
            SendPending(handler);
        }
        Send(null, handler);
    }

    private void SendPending(PacketHandler handler)
    {
        var frame = ffmpeg.av_frame_alloc();
        var count = _pending.Length / 2;
        frame->nb_samples = count;
        frame->format = (int)AVSampleFormat.AV_SAMPLE_FMT_FLTP;
        frame->sample_rate = Rate;
        ffmpeg.av_channel_layout_copy(&frame->ch_layout, &_codec->ch_layout);
        Ffmpeg.Check(ffmpeg.av_frame_get_buffer(frame, 0), "Out of memory");
        var left = (float*)frame->data[0];
        var right = (float*)frame->data[1];
        for (var i = 0; i < count; i++) { left[i] = _pending[i * 2]; right[i] = _pending[i * 2 + 1]; }
        frame->pts = _position;
        _position += count;
        _filled = 0;
        try { Send(frame, handler); }
        finally { ffmpeg.av_frame_free(&frame); }
    }

    private void Send(AVFrame* frame, PacketHandler handler)
    {
        Ffmpeg.Check(ffmpeg.avcodec_send_frame(_codec, frame), "Could not encode the sound");
        while (true)
        {
            var result = ffmpeg.avcodec_receive_packet(_codec, _packet);
            if (result == Ffmpeg.Again || result == Ffmpeg.EndOfFile) return;
            Ffmpeg.Check(result, "Could not encode the sound");
            handler(_packet);
            ffmpeg.av_packet_unref(_packet);
        }
    }

    public void Dispose()
    {
        var codec = _codec; ffmpeg.avcodec_free_context(&codec); _codec = null;
        var packet = _packet; ffmpeg.av_packet_free(&packet); _packet = null;
    }
}
