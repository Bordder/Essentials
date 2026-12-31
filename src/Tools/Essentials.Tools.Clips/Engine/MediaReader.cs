using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

public sealed record AudioTrackInfo(int Stream, string Label);
public sealed record SubtitleTrackInfo(int Stream, string Label);

/// <summary>What is known about a file before playing it.</summary>
public sealed record MediaDetails(
    string Path, double Duration, bool HasVideo, int Width, int Height, double FrameRate, int Rotation,
    string VideoCodec, string AudioCodec, bool IsHdr, IReadOnlyList<AudioTrackInfo> Audio, IReadOnlyList<SubtitleTrackInfo> Subtitles);

/// <summary>Opens any file FFmpeg can read, and decodes it one step at a time.</summary>
public sealed unsafe class MediaReader : IDisposable
{
    private readonly AVFormatContext* _format;
    private readonly AVPacket* _packet = Ffmpeg.NewPacket();
    private readonly Dictionary<int, nint> _decoders = [];
    private AVCodecContext_get_format? _pickFormat;
    private AVBufferRef* _device;

    public AVFormatContext* Format => _format;
    public MediaDetails Details { get; }
    public int VideoStream { get; } = -1;
    public int AudioStream { get; private set; } = -1;
    public int SubtitleStream { get; set; } = -1;
    public bool UsesGpu => _device is not null;

    /// <summary>Where the file's own clock starts. Times given to callers always start at zero.</summary>
    public double StartTime { get; }

    public MediaReader(string path, bool preferGpu = false)
    {
        Ffmpeg.Load();
        AVFormatContext* format = null;
        Ffmpeg.Check(ffmpeg.avformat_open_input(&format, path, null, null), "Could not open this file");
        _format = format;
        try
        {
            Ffmpeg.Check(ffmpeg.avformat_find_stream_info(_format, null), "Could not read this file");
            StartTime = _format->start_time == ffmpeg.AV_NOPTS_VALUE ? 0 : _format->start_time / (double)ffmpeg.AV_TIME_BASE;
            VideoStream = ffmpeg.av_find_best_stream(_format, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
            // Album art is a "video" of one picture. Treat the file as music.
            if (VideoStream >= 0 && (_format->streams[VideoStream]->disposition & ffmpeg.AV_DISPOSITION_ATTACHED_PIC) != 0) VideoStream = -1;
            AudioStream = ffmpeg.av_find_best_stream(_format, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, VideoStream, null, 0);
            Details = Describe(path);
            if (VideoStream < 0 && AudioStream < 0) throw new MediaException("There is no video or sound in this file.");
            if (VideoStream >= 0) OpenDecoder(VideoStream, preferGpu);
            if (AudioStream >= 0)
            {
                // A file whose sound can't be decoded can still show its picture.
                try { OpenDecoder(AudioStream, false); }
                catch (MediaException) when (VideoStream >= 0) { AudioStream = -1; }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private MediaDetails Describe(string path)
    {
        List<AudioTrackInfo> audio = [];
        List<SubtitleTrackInfo> subtitles = [];
        for (var i = 0; i < _format->nb_streams; i++)
        {
            var stream = _format->streams[i];
            var kind = stream->codecpar->codec_type;
            if (kind is not (AVMediaType.AVMEDIA_TYPE_AUDIO or AVMediaType.AVMEDIA_TYPE_SUBTITLE)) continue;
            var language = Ffmpeg.Tag(stream->metadata, "language");
            var title = Ffmpeg.Tag(stream->metadata, "title") ?? Ffmpeg.Tag(stream->metadata, "handler_name");
            if (title is "SoundHandler" or "SubtitleHandler") title = null;
            var number = kind == AVMediaType.AVMEDIA_TYPE_AUDIO ? audio.Count + 1 : subtitles.Count + 1;
            var label = string.Join(", ", new[] { title, language is "und" ? null : language }.Where(part => !string.IsNullOrWhiteSpace(part)));
            if (label.Length == 0) label = $"Track {number}";
            if (kind == AVMediaType.AVMEDIA_TYPE_AUDIO) audio.Add(new(i, label));
            else if (IsText(stream->codecpar->codec_id)) subtitles.Add(new(i, label));
        }

        var duration = _format->duration > 0 ? _format->duration / (double)ffmpeg.AV_TIME_BASE : 0;
        int width = 0, height = 0, rotation = 0;
        double rate = 0;
        var hdr = false;
        string videoCodec = "", audioCodec = "";
        if (VideoStream >= 0)
        {
            var stream = _format->streams[VideoStream];
            var parameters = stream->codecpar;
            width = parameters->width;
            height = parameters->height;
            var aspect = ffmpeg.av_guess_sample_aspect_ratio(_format, stream, null);
            if (aspect.num > 0 && aspect.den > 0) width = (int)Math.Round(width * (double)aspect.num / aspect.den);
            var guess = ffmpeg.av_guess_frame_rate(_format, stream, null);
            rate = guess.den > 0 ? guess.num / (double)guess.den : 0;
            hdr = parameters->color_trc is AVColorTransferCharacteristic.AVCOL_TRC_SMPTE2084 or AVColorTransferCharacteristic.AVCOL_TRC_ARIB_STD_B67;
            videoCodec = CodecName(parameters->codec_id);
            var side = ffmpeg.av_packet_side_data_get(parameters->coded_side_data, parameters->nb_coded_side_data, AVPacketSideDataType.AV_PKT_DATA_DISPLAYMATRIX);
            if (side is not null)
            {
                var angle = -ffmpeg.av_display_rotation_get(*(int_array9*)side->data);
                if (!double.IsNaN(angle)) rotation = ((int)Math.Round(angle / 90) * 90 % 360 + 360) % 360;
            }
        }
        if (AudioStream >= 0) audioCodec = CodecName(_format->streams[AudioStream]->codecpar->codec_id);
        return new MediaDetails(path, duration, VideoStream >= 0, width, height, rate, rotation, videoCodec, audioCodec, hdr, audio, subtitles);
    }

    private static string CodecName(AVCodecID id) => id switch
    {
        AVCodecID.AV_CODEC_ID_H264 => "H.264",
        AVCodecID.AV_CODEC_ID_HEVC => "HEVC",
        AVCodecID.AV_CODEC_ID_AV1 => "AV1",
        _ => ffmpeg.avcodec_get_name(id).ToUpperInvariant(),
    };

    private static bool IsText(AVCodecID id)
    {
        var descriptor = ffmpeg.avcodec_descriptor_get(id);
        return descriptor is not null && (descriptor->props & ffmpeg.AV_CODEC_PROP_TEXT_SUB) != 0;
    }

    private AVCodecContext* OpenDecoder(int stream, bool preferGpu)
    {
        if (_decoders.TryGetValue(stream, out var known)) return (AVCodecContext*)known;
        var parameters = _format->streams[stream]->codecpar;
        var decoder = ffmpeg.avcodec_find_decoder(parameters->codec_id);
        if (decoder is null) throw new MediaException($"This file uses {CodecName(parameters->codec_id)}, which can't be played.");
        var codec = ffmpeg.avcodec_alloc_context3(decoder);
        ffmpeg.avcodec_parameters_to_context(codec, parameters);
        codec->pkt_timebase = _format->streams[stream]->time_base;
        codec->thread_count = 0;
        if (preferGpu && OperatingSystem.IsWindows()) UseGpu(codec, decoder);
        var result = ffmpeg.avcodec_open2(codec, decoder, null);
        if (result < 0)
        {
            ffmpeg.avcodec_free_context(&codec);
            Ffmpeg.Check(result, "Could not start decoding");
        }
        _decoders[stream] = (nint)codec;
        return codec;
    }

    private void UseGpu(AVCodecContext* codec, AVCodec* decoder)
    {
        const AVHWDeviceType kind = AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA;
        for (var i = 0; ffmpeg.avcodec_get_hw_config(decoder, i) is not null; i++)
        {
            var config = ffmpeg.avcodec_get_hw_config(decoder, i);
            if (config->device_type != kind || (config->methods & 1 /* AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX */) == 0) continue;
            AVBufferRef* device = null;
            if (ffmpeg.av_hwdevice_ctx_create(&device, kind, null, null, 0) < 0) return;
            _device = device;
            codec->hw_device_ctx = ffmpeg.av_buffer_ref(device);
            var wanted = config->pix_fmt;
            _pickFormat = (context, formats) =>
            {
                for (var format = formats; *format != AVPixelFormat.AV_PIX_FMT_NONE; format++) if (*format == wanted) return wanted;
                return ffmpeg.avcodec_default_get_format(context, formats);
            };
            codec->get_format = _pickFormat;
            return;
        }
    }

    public AVRational TimeBase(int stream) => _format->streams[stream]->time_base;

    public double Time(AVFrame* frame, int stream)
    {
        var pts = frame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE ? frame->best_effort_timestamp : frame->pts;
        return pts == ffmpeg.AV_NOPTS_VALUE ? double.NaN : Ffmpeg.Seconds(pts, TimeBase(stream)) - StartTime;
    }

    public void SelectAudio(int stream)
    {
        OpenDecoder(stream, false);
        AudioStream = stream;
    }

    /// <summary>Jumps to the last key frame at or before the time.</summary>
    public void Seek(double seconds)
    {
        // Broadcast and camera files (.ts, .mpg) have no index, and FFmpeg can land just after the key frame. Aim earlier.
        if (_format->iformat is not null && Ffmpeg.Text(_format->iformat->name).StartsWith("mpeg", StringComparison.Ordinal)) seconds -= 1;
        var target = (long)((Math.Max(0, seconds) + StartTime) * ffmpeg.AV_TIME_BASE);
        var result = ffmpeg.avformat_seek_file(_format, -1, long.MinValue, target, target, 0);
        if (result < 0) result = ffmpeg.av_seek_frame(_format, -1, target, ffmpeg.AVSEEK_FLAG_BACKWARD);
        // Some streams can't be searched by time. The beginning always works for a file.
        if (result < 0) Ffmpeg.Check(ffmpeg.av_seek_frame(_format, -1, 0, ffmpeg.AVSEEK_FLAG_BACKWARD | ffmpeg.AVSEEK_FLAG_ANY), "Could not jump in this file");
        foreach (var codec in _decoders.Values) ffmpeg.avcodec_flush_buffers((AVCodecContext*)codec);
    }

    /// <summary>Reads the next packet of a stream in use. The caller frees it. Null at the end of the file.</summary>
    public AVPacket* ReadPacket(bool everyStream = false)
    {
        while (true)
        {
            var result = ffmpeg.av_read_frame(_format, _packet);
            if (result == Ffmpeg.EndOfFile) return null;
            // A cut-off download ends with an error here. What came before it still plays.
            if (result < 0) return null;
            var stream = _packet->stream_index;
            if (everyStream || stream == VideoStream || stream == AudioStream || stream == SubtitleStream)
            {
                var copy = ffmpeg.av_packet_alloc();
                ffmpeg.av_packet_move_ref(copy, _packet);
                return copy;
            }
            ffmpeg.av_packet_unref(_packet);
        }
    }

    /// <summary>Gives a packet to its decoder. Null tells it that the file has ended. Damaged packets are skipped.</summary>
    public void Send(int stream, AVPacket* packet)
    {
        var result = ffmpeg.avcodec_send_packet(OpenDecoder(stream, false), packet);
        if (result == ffmpeg.AVERROR(ffmpeg.ENOMEM)) Ffmpeg.Check(result, "Could not decode");
    }

    public bool Receive(int stream, AVFrame* frame, out bool ended)
    {
        ffmpeg.av_frame_unref(frame);
        while (true)
        {
            var result = ffmpeg.avcodec_receive_frame((AVCodecContext*)_decoders[stream], frame);
            ended = result == Ffmpeg.EndOfFile;
            if (result >= 0) break;
            if (ended || result == Ffmpeg.Again) return false;
            if (UsesGpu) Ffmpeg.Check(result, "Could not decode on the graphics card");
            return false;
        }
        if (frame->hw_frames_ctx is null) return true;
        var copy = ffmpeg.av_frame_alloc();
        var moved = ffmpeg.av_hwframe_transfer_data(copy, frame, 0);
        ffmpeg.av_frame_copy_props(copy, frame);
        ffmpeg.av_frame_unref(frame);
        ffmpeg.av_frame_move_ref(frame, copy);
        ffmpeg.av_frame_free(&copy);
        Ffmpeg.Check(moved, "Could not copy a frame from the graphics card");
        return true;
    }

    /// <summary>Decodes a text subtitle, if the packet holds one.</summary>
    public SubtitleCue? DecodeSubtitle(AVPacket* packet)
    {
        AVSubtitle subtitle;
        int got;
        if (ffmpeg.avcodec_decode_subtitle2(OpenDecoder(packet->stream_index, false), &subtitle, &got, packet) < 0 || got == 0) return null;
        var lines = new List<string>();
        for (var i = 0; i < subtitle.num_rects; i++)
        {
            var rect = subtitle.rects[i];
            var text = rect->ass is not null ? Subtitles.FromAss(Ffmpeg.Text(rect->ass)) : Ffmpeg.Text(rect->text);
            if (text.Length > 0) lines.Add(text);
        }
        var timeBase = TimeBase(packet->stream_index);
        var start = Ffmpeg.Seconds(packet->pts, timeBase) - StartTime;
        var length = packet->duration > 0 ? Ffmpeg.Seconds(packet->duration, timeBase) : subtitle.end_display_time / 1000.0;
        ffmpeg.avsubtitle_free(&subtitle);
        return lines.Count == 0 ? null : new SubtitleCue(start, start + (length > 0 ? length : 4), string.Join('\n', lines));
    }

    public void Dispose()
    {
        foreach (var known in _decoders.Values)
        {
            var codec = (AVCodecContext*)known;
            ffmpeg.avcodec_free_context(&codec);
        }
        _decoders.Clear();
        var device = _device; ffmpeg.av_buffer_unref(&device); _device = null;
        var packet = _packet; ffmpeg.av_packet_free(&packet);
        var format = _format;
        ffmpeg.avformat_close_input(&format);
    }
}
