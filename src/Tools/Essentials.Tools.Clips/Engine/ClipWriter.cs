using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

/// <summary>The codec details of one track, kept after the encoder that made them is gone.</summary>
public sealed unsafe class TrackFormat : IDisposable
{
    public AVCodecParameters* Parameters { get; private set; }
    public AVRational TimeBase { get; }
    public string Title { get; }
    public bool IsVideo => Parameters->codec_type == AVMediaType.AVMEDIA_TYPE_VIDEO;

    public TrackFormat(AVCodecContext* codec, string title)
    {
        Parameters = ffmpeg.avcodec_parameters_alloc();
        ffmpeg.avcodec_parameters_from_context(Parameters, codec);
        TimeBase = codec->time_base;
        Title = title;
    }

    public TrackFormat(AVStream* stream, string title)
    {
        Parameters = ffmpeg.avcodec_parameters_alloc();
        ffmpeg.avcodec_parameters_copy(Parameters, stream->codecpar);
        Parameters->codec_tag = stream->codecpar->codec_id == AVCodecID.AV_CODEC_ID_HEVC ? 0x31637668u : 0;
        TimeBase = stream->time_base;
        Title = title;
    }

    public void Dispose()
    {
        var parameters = Parameters;
        ffmpeg.avcodec_parameters_free(&parameters);
        Parameters = null;
    }
}

/// <summary>
/// Writes one clip. While recording, the file is written in pieces, so a crash or power cut
/// leaves everything up to the last second playable.
/// </summary>
public sealed unsafe class ClipWriter : IDisposable
{
    private readonly TrackFormat[] _tracks;
    private AVFormatContext* _format;
    private bool _open;

    public string Path { get; }

    public ClipWriter(string path, IEnumerable<TrackFormat> tracks, bool survivesCrash)
    {
        Path = path;
        _tracks = [.. tracks];
        try
        {
            AVFormatContext* format;
            Ffmpeg.Check(ffmpeg.avformat_alloc_output_context2(&format, null, null, path), "Could not create the file");
            _format = format;
            var firstAudio = true;
            foreach (var track in _tracks)
            {
                var stream = ffmpeg.avformat_new_stream(_format, null);
                ffmpeg.avcodec_parameters_copy(stream->codecpar, track.Parameters);
                stream->time_base = track.TimeBase;
                if (track.Title.Length > 0) ffmpeg.av_dict_set(&stream->metadata, "handler_name", track.Title, 0);
                if (track.IsVideo || firstAudio) stream->disposition |= ffmpeg.AV_DISPOSITION_DEFAULT;
                if (!track.IsVideo) firstAudio = false;
            }
            Ffmpeg.Check(ffmpeg.avio_open(&_format->pb, path, ffmpeg.AVIO_FLAG_WRITE), "Could not create the file");
            _open = true;
            AVDictionary* options = null;
            var isMp4 = System.IO.Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".mov" or ".m4v";
            if (isMp4) ffmpeg.av_dict_set(&options, "movflags", survivesCrash ? "+hybrid_fragmented" : "+faststart", 0);
            var result = ffmpeg.avformat_write_header(_format, &options);
            ffmpeg.av_dict_free(&options);
            Ffmpeg.Check(result, "Could not start the file");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Takes over the packet's contents. Times are in the track's own time base.</summary>
    public void Write(int track, AVPacket* packet)
    {
        var stream = _format->streams[track];
        ffmpeg.av_packet_rescale_ts(packet, _tracks[track].TimeBase, stream->time_base);
        packet->stream_index = track;
        packet->pos = -1;
        Ffmpeg.Check(ffmpeg.av_interleaved_write_frame(_format, packet), "Could not write to the clip");
    }

    public void Finish()
    {
        var result = ffmpeg.av_write_trailer(_format);
        var close = ffmpeg.avio_closep(&_format->pb);
        _open = false;
        Ffmpeg.Check(result, "Could not finish the clip");
        Ffmpeg.Check(close, "Could not finish the clip");
    }

    public void Dispose()
    {
        if (_format is null) return;
        if (_open) ffmpeg.avio_closep(&_format->pb);
        ffmpeg.avformat_free_context(_format);
        _format = null;
    }
}
