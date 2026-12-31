using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

/// <summary>A single picture from a file, for the library and for "save this frame".</summary>
public sealed record StillPicture(int Width, int Height, int Stride, byte[] Pixels, MediaDetails Details)
{
    /// <param name="time">Null picks one a little way in, because clips often start on black.</param>
    public static unsafe StillPicture? Grab(string path, double? time, int maxWidth, int maxHeight)
    {
        using var reader = new MediaReader(path);
        var details = reader.Details;
        if (!details.HasVideo) return new StillPicture(0, 0, 0, [], details);
        var target = time ?? Math.Min(details.Duration * 0.2, 10);
        reader.Seek(target);
        var slack = details.FrameRate > 0 ? 0.5 / details.FrameRate : 0.005;
        AVFrame* frame = ffmpeg.av_frame_alloc(), best = ffmpeg.av_frame_alloc();
        FilterGraph? graph = null;
        try
        {
            var fileEnded = false;
            while (true)
            {
                var got = reader.Receive(reader.VideoStream, frame, out var ended);
                if (got)
                {
                    ffmpeg.av_frame_unref(best);
                    ffmpeg.av_frame_move_ref(best, frame);
                    if (time is null || reader.Time(best, reader.VideoStream) >= target - slack) break;
                    continue;
                }
                if (ended || fileEnded) break;
                var packet = reader.ReadPacket();
                fileEnded = packet is null;
                if (packet is null || packet->stream_index == reader.VideoStream) reader.Send(reader.VideoStream, packet);
                ffmpeg.av_packet_free(&packet);
            }
            if (best->width == 0) return null;
            var (width, height) = ClipMath.Fit(details.Width, details.Height, maxWidth, maxHeight, details.Rotation);
            var turn = details.Rotation switch { 90 => ",transpose=clock", 180 => ",hflip,vflip", 270 => ",transpose=cclock", _ => "" };
            if (best->colorspace == AVColorSpace.AVCOL_SPC_UNSPECIFIED && best->height > 576) best->colorspace = AVColorSpace.AVCOL_SPC_BT709;
            graph = FilterGraph.ForVideo(best, reader.TimeBase(reader.VideoStream), $"scale={width}:{height}:flags=bicubic,format=bgra{turn}");
            graph.Push(best);
            graph.Push(null);
            if (!graph.Pull(frame, out _)) return null;
            var pixels = new byte[frame->linesize[0] * frame->height];
            new ReadOnlySpan<byte>(frame->data[0], pixels.Length).CopyTo(pixels);
            return new StillPicture(frame->width, frame->height, frame->linesize[0], pixels, details);
        }
        finally
        {
            ffmpeg.av_frame_free(&frame);
            ffmpeg.av_frame_free(&best);
            graph?.Dispose();
        }
    }
}
