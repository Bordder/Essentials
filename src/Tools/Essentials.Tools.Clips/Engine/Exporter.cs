using System.Globalization;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

public enum ExportKind
{
    /// <summary>Copies the video as it is. Instant and lossless, but starts at the key frame before the chosen start.</summary>
    Copy,
    /// <summary>Encodes again. Starts and ends on the exact frame.</summary>
    Encode,
    /// <summary>Encodes to stay under a file size, for chats with a limit.</summary>
    FitSize,
    Gif,
}

public sealed record ExportOptions
{
    public required string Source { get; init; }
    public required string Target { get; init; }
    public required double Start { get; init; }
    public required double End { get; init; }
    public ExportKind Kind { get; init; } = ExportKind.Copy;
    /// <summary>Zero keeps the original height.</summary>
    public int MaxHeight { get; init; }
    public long MaxBytes { get; init; }
    public bool Mute { get; init; }
    public ClipQuality Quality { get; init; } = ClipQuality.Best;
    public Action<string> Log { get; init; } = _ => { };
}

/// <summary>Cuts and converts clips. The source file is only ever read.</summary>
public static unsafe class Exporter
{
    /// <summary>
    /// Writes to a temporary name first, so a cancelled or failed export leaves nothing behind
    /// that looks finished. Returns the final path.
    /// </summary>
    public static string Run(ExportOptions options, IProgress<double>? progress, CancellationToken cancel)
    {
        if (options.End - options.Start < 0.05) throw new MediaException("The selection is too short to save.");
        if (Path.GetFullPath(options.Source).Equals(Path.GetFullPath(options.Target), StringComparison.OrdinalIgnoreCase))
            throw new MediaException("Choose a different name. The original clip stays as it is.");
        Ffmpeg.Load();
        var extension = Path.GetExtension(options.Target);
        var temporary = Path.Combine(Path.GetDirectoryName(options.Target)!, $".{Guid.NewGuid():N}{extension}");
        try
        {
            switch (options.Kind)
            {
                case ExportKind.Copy: Copy(options, temporary, progress, cancel); break;
                case ExportKind.Gif: Gif(options, temporary, progress, cancel); break;
                case ExportKind.FitSize: Fit(options, temporary, progress, cancel); break;
                default: Encode(options, temporary, null, progress, cancel); break;
            }
            File.Move(temporary, options.Target, overwrite: true);
            return options.Target;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // ---- Lossless ----

    private static void Copy(ExportOptions options, string target, IProgress<double>? progress, CancellationToken cancel)
    {
        using var reader = new MediaReader(options.Source);
        var streams = new Dictionary<int, int>();
        var tracks = new List<TrackFormat>();
        try
        {
            for (var i = 0; i < reader.Format->nb_streams; i++)
            {
                var kind = reader.Format->streams[i]->codecpar->codec_type;
                var keep = i == reader.VideoStream || kind == AVMediaType.AVMEDIA_TYPE_AUDIO && !options.Mute;
                if (!keep) continue;
                streams[i] = tracks.Count;
                tracks.Add(new TrackFormat(reader.Format->streams[i], Ffmpeg.Tag(reader.Format->streams[i]->metadata, "handler_name") ?? ""));
            }
            if (tracks.Count == 0) throw new MediaException("Nothing is left to save with the sound turned off.");

            ClipWriter writer;
            try { writer = new ClipWriter(target, tracks, survivesCrash: false); }
            catch (MediaException) { throw new MediaException("This format can't be copied as it is. Choose Exact cut instead."); }
            using var _ = writer;
            reader.Seek(options.Start);
            // The picture decides where the clip starts. Sound from before that point would come out ahead of it.
            var start = reader.VideoStream >= 0 ? double.NaN : options.Start;
            var held = new Queue<nint>();
            var done = new HashSet<int>();
            try
            {
                while (done.Count < streams.Count)
                {
                    cancel.ThrowIfCancellationRequested();
                    var packet = reader.ReadPacket(everyStream: true);
                    if (packet is null) break;
                    if (!streams.ContainsKey(packet->stream_index) || packet->pts == ffmpeg.AV_NOPTS_VALUE && packet->dts == ffmpeg.AV_NOPTS_VALUE)
                    {
                        Ffmpeg.Free(packet);
                        continue;
                    }
                    held.Enqueue((nint)packet);
                    if (double.IsNaN(start))
                    {
                        if (packet->stream_index != reader.VideoStream || (packet->flags & ffmpeg.AV_PKT_FLAG_KEY) == 0) continue;
                        start = TimeOf(packet);
                    }
                    while (held.TryDequeue(out var next)) WriteOne((AVPacket*)next);
                }
            }
            finally
            {
                while (held.TryDequeue(out var left)) Ffmpeg.Free((AVPacket*)left);
            }
            writer.Finish();

            double TimeOf(AVPacket* packet) => Ffmpeg.Seconds(packet->pts != ffmpeg.AV_NOPTS_VALUE ? packet->pts : packet->dts, reader.TimeBase(packet->stream_index)) - reader.StartTime;

            void WriteOne(AVPacket* packet)
            {
                try
                {
                    var stream = packet->stream_index;
                    var time = TimeOf(packet);
                    // With B-frames, pictures are stored out of order. Decode time says when it is safe to stop.
                    var order = packet->dts != ffmpeg.AV_NOPTS_VALUE ? Ffmpeg.Seconds(packet->dts, reader.TimeBase(stream)) - reader.StartTime : time;
                    if (order >= options.End) { done.Add(stream); return; }
                    if (time < start - 0.0005 || time >= options.End) return;
                    var timeBase = reader.TimeBase(stream);
                    var shift = (long)Math.Round((start + reader.StartTime) * timeBase.den / timeBase.num);
                    if (packet->pts != ffmpeg.AV_NOPTS_VALUE) packet->pts -= shift;
                    if (packet->dts != ffmpeg.AV_NOPTS_VALUE) packet->dts -= shift;
                    writer.Write(streams[stream], packet);
                    progress?.Report(Math.Clamp((time - start) / (options.End - start), 0, 1));
                }
                finally { Ffmpeg.Free(packet); }
            }
        }
        finally
        {
            foreach (var track in tracks) track.Dispose();
        }
    }

    // ---- Encoded ----

    /// <summary>
    /// Whether the whole file can be sent as it is. Only H.264 in an MP4 counts, because that plays for everybody,
    /// and a phone's turned or an HDR video is better off converted.
    /// </summary>
    public static bool CanSendAsIs(ExportOptions options, MediaDetails details, long size) =>
        size <= options.MaxBytes && options.MaxHeight == 0 && details is { VideoCodec: "H.264", Rotation: 0, IsHdr: false }
        && Path.GetExtension(options.Source).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
        && options.Start <= 0.001 && options.End >= details.Duration - 0.001;

    public static FitPlan Plan(ExportOptions options, MediaDetails details, double scale = 1)
    {
        var (width, height) = details.Rotation is 90 or 270 ? (details.Height, details.Width) : (details.Width, details.Height);
        return ClipMath.PlanFor(options.MaxBytes, options.End - options.Start, width, height, details.FrameRate, details.Audio.Count > 0 && !options.Mute, options.MaxHeight, scale);
    }

    private static void Fit(ExportOptions options, string target, IProgress<double>? progress, CancellationToken cancel)
    {
        MediaDetails details;
        using (var reader = new MediaReader(options.Source)) details = reader.Details;
        if (!details.HasVideo) throw new MediaException("Only video can be fitted to a size.");
        var size = new FileInfo(options.Source).Length;
        if (CanSendAsIs(options, details, size))
        {
            // To the very end, because the last sound can run past the length that the file claims.
            Copy(options with { Start = 0, End = details.Duration + 10 }, target, progress, cancel);
            if (new FileInfo(target).Length <= options.MaxBytes) return;
        }
        // A short part has room to spare. More than the original had only makes a bigger file, not a better one.
        var enough = details.Duration > 0 ? Math.Max(1_000_000, (long)(size * 8 / details.Duration * 1.5)) : long.MaxValue;
        var scale = 1.0;
        for (var attempt = 0; ; attempt++)
        {
            var plan = Plan(options, details, scale);
            if (!plan.IsPossible)
                throw new MediaException($"{ClipMath.Clock(options.End - options.Start)} is too long to fit in {ClipMath.Limit(options.MaxBytes)}. Choose a shorter part.");
            var most = Math.Min(enough, ClipMath.BitRate(details.Width, details.Height, plan.Fps, ClipQuality.Best, VideoCodec.H264));
            plan = plan with { VideoRate = Math.Min(plan.VideoRate, most) };
            Encode(options, target, plan, progress, cancel);
            var made = new FileInfo(target).Length;
            if (made <= options.MaxBytes) return;
            // Encoders overshoot on busy scenes. Aim lower by as much as this one missed.
            if (attempt == 3) throw new MediaException($"This part would not fit in {ClipMath.Limit(options.MaxBytes)}. Choose a shorter part.");
            scale *= options.MaxBytes / (double)made * 0.93;
        }
    }

    private static void Encode(ExportOptions options, string target, FitPlan? plan, IProgress<double>? progress, CancellationToken cancel)
    {
        using var reader = new MediaReader(options.Source);
        var details = reader.Details;
        var hasSound = reader.AudioStream >= 0 && !options.Mute;
        if (!details.HasVideo && !hasSound) throw new MediaException("Nothing is left to save with the sound turned off.");

        VideoEncoder? video = null;
        AudioEncoder? audio = null;
        FilterGraph? videoGraph = null, audioGraph = null;
        ClipWriter? writer = null;
        List<TrackFormat> tracks = [];
        var waiting = new List<(int Track, nint Packet)>();
        AVFrame* frame = ffmpeg.av_frame_alloc(), filtered = ffmpeg.av_frame_alloc();
        long soundWritten = 0, lastPts = -1;
        try
        {
            var fps = plan?.Fps ?? Math.Clamp((int)Math.Round(details.FrameRate > 0 ? details.FrameRate : 30), 1, 240);
            if (hasSound) audio = new AudioEncoder(plan?.AudioRate ?? 192_000);
            Decode(reader, options, details.HasVideo, hasSound, frame, cancel, (isVideo, time) =>
            {
                if (isVideo) AddVideo(time); else AddSound(time);
            });
            if (details.HasVideo && video is null) throw new MediaException("There is no picture in the selected part.");
            // Finish both chains.
            if (videoGraph is not null) { videoGraph.Push(null); PullVideo(); }
            if (audioGraph is not null) { audioGraph.Push(null); PullSound(); }
            video?.Encode(null, 0, false, packet => Write(0, packet));
            if (audio is not null) audio.Finish(packet => Write(details.HasVideo ? 1 : 0, packet));
            OpenWriter();
            writer!.Finish();

            void AddVideo(double time)
            {
                if (videoGraph is null)
                {
                    var (width, height) = details.Rotation is 90 or 270 ? (details.Height, details.Width) : (details.Width, details.Height);
                    (width, height) = ClipMath.Scale(width, height, plan?.Height ?? options.MaxHeight);
                    var turn = details.Rotation switch { 90 => "transpose=clock,", 180 => "hflip,vflip,", 270 => "transpose=cclock,", _ => "" };
                    if (frame->colorspace == AVColorSpace.AVCOL_SPC_UNSPECIFIED && frame->height > 576) frame->colorspace = AVColorSpace.AVCOL_SPC_BT709;
                    videoGraph = FilterGraph.ForVideo(frame, reader.TimeBase(reader.VideoStream),
                        $"{turn}scale={width}:{height}:flags=lanczos:out_color_matrix=bt709:out_range=tv,setsar=1,fps={fps},format=nv12");
                }
                if (frame->colorspace == AVColorSpace.AVCOL_SPC_UNSPECIFIED && frame->height > 576) frame->colorspace = AVColorSpace.AVCOL_SPC_BT709;
                var timeBase = reader.TimeBase(reader.VideoStream);
                frame->pts = (long)Math.Round(Math.Max(0, time - options.Start) * timeBase.den / timeBase.num);
                frame->pict_type = AVPictureType.AV_PICTURE_TYPE_NONE;
                videoGraph.Push(frame);
                PullVideo();
                progress?.Report(Math.Clamp((time - options.Start) / (options.End - options.Start), 0, 1));
            }

            void PullVideo()
            {
                while (videoGraph!.Pull(filtered, out _))
                {
                    if (video is null)
                    {
                        var rate = plan?.VideoRate ?? ClipMath.BitRate(filtered->width, filtered->height, fps, options.Quality, VideoCodec.H264);
                        var settings = new VideoSettings(filtered->width, filtered->height, fps, rate) { KeySeconds = plan is null ? 1 : 4 };
                        video = VideoEncoder.Open(EncoderChoice.For(VideoCodec.H264, gpuFrames: false), settings, filtered, options.Log);
                    }
                    var pts = Math.Max(filtered->pts, lastPts + 1);
                    if (pts >= Math.Ceiling((options.End - options.Start) * fps)) continue;
                    lastPts = pts;
                    video.Encode(filtered, pts, false, packet => Write(0, packet));
                }
            }

            void AddSound(double time)
            {
                audioGraph ??= FilterGraph.ForAudio(frame, Ffmpeg.Rational(1, frame->sample_rate), $"aresample={AudioEncoder.Rate}:async=1,aformat=sample_fmts=flt:channel_layouts=stereo");
                frame->pts = (long)Math.Round((time - options.Start) * frame->sample_rate);
                audioGraph.Push(frame);
                PullSound();
                if (!details.HasVideo) progress?.Report(Math.Clamp((time - options.Start) / (options.End - options.Start), 0, 1));
            }

            void PullSound()
            {
                while (audioGraph!.Pull(filtered, out _))
                {
                    var samples = new ReadOnlySpan<float>(filtered->data[0], filtered->nb_samples * 2);
                    var at = (long)Math.Round(Ffmpeg.Seconds(filtered->pts, audioGraph.TimeBase) * AudioEncoder.Rate);
                    // Cut the block at the exact start, or fill in when the sound begins late.
                    if (at < soundWritten) samples = samples[(int)Math.Min(samples.Length, (soundWritten - at) * 2)..];
                    else if (at > soundWritten + 32) Silence(at - soundWritten);
                    var room = (long)((options.End - options.Start) * AudioEncoder.Rate) - soundWritten;
                    if (room <= 0) continue;
                    if (samples.Length / 2 > room) samples = samples[..((int)room * 2)];
                    Sound(samples);
                }
            }

            void Silence(long count)
            {
                var block = new float[Math.Min(count, AudioEncoder.Rate) * 2];
                for (; count > 0; count -= block.Length / 2) Sound(block.AsSpan(0, (int)Math.Min(block.Length, count * 2)));
            }

            void Sound(ReadOnlySpan<float> samples)
            {
                audio!.Encode(samples, packet => Write(details.HasVideo ? 1 : 0, packet));
                soundWritten += samples.Length / 2;
            }

            void Write(int track, AVPacket* packet)
            {
                // The file can only be opened once the picture's encoder exists.
                if (writer is null && details.HasVideo && video is null) { waiting.Add((track, (nint)ffmpeg.av_packet_clone(packet))); return; }
                OpenWriter();
                writer!.Write(track, packet);
            }

            void OpenWriter()
            {
                if (writer is not null) return;
                if (video is not null) tracks.Add(new TrackFormat(video.Codec, "Video"));
                if (audio is not null) tracks.Add(new TrackFormat(audio.Codec, "Sound"));
                writer = new ClipWriter(target, tracks, survivesCrash: false);
                foreach (var (track, known) in waiting)
                {
                    var packet = (AVPacket*)known;
                    writer.Write(track, packet);
                    Ffmpeg.Free(packet);
                }
                waiting.Clear();
            }
        }
        finally
        {
            foreach (var (_, known) in waiting) Ffmpeg.Free((AVPacket*)known);
            Ffmpeg.Free(frame);
            Ffmpeg.Free(filtered);
            writer?.Dispose();
            videoGraph?.Dispose();
            audioGraph?.Dispose();
            video?.Dispose();
            audio?.Dispose();
            foreach (var track in tracks) track.Dispose();
        }
    }

    private static void Gif(ExportOptions options, string target, IProgress<double>? progress, CancellationToken cancel)
    {
        if (options.End - options.Start > 30.01) throw new MediaException("A GIF can be 30 seconds at most. Longer ones get enormous.");
        using var reader = new MediaReader(options.Source);
        if (!reader.Details.HasVideo) throw new MediaException("There is no picture to make a GIF from.");
        var details = reader.Details;
        FilterGraph? graph = null;
        AVFormatContext* format = null;
        AVCodecContext* codec = null;
        AVFrame* frame = ffmpeg.av_frame_alloc(), filtered = ffmpeg.av_frame_alloc();
        var packet = ffmpeg.av_packet_alloc();
        try
        {
            var (width, height) = details.Rotation is 90 or 270 ? (details.Height, details.Width) : (details.Width, details.Height);
            (width, height) = ClipMath.Scale(width, height, options.MaxHeight > 0 ? options.MaxHeight : 360);
            var turn = details.Rotation switch { 90 => "transpose=clock,", 180 => "hflip,vflip,", 270 => "transpose=cclock,", _ => "" };
            Decode(reader, options, true, false, frame, cancel, (_, time) =>
            {
                var timeBase = reader.TimeBase(reader.VideoStream);
                // One palette for the whole clip, made from its own colours, is what keeps a GIF from looking grainy.
                graph ??= FilterGraph.ForVideo(frame, timeBase,
                    string.Create(CultureInfo.InvariantCulture, $"{turn}fps=15,scale={width}:{height}:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle"));
                frame->pts = (long)Math.Round(Math.Max(0, time - options.Start) * timeBase.den / timeBase.num);
                graph.Push(frame);
                progress?.Report(Math.Clamp((time - options.Start) / (options.End - options.Start), 0, 1) * 0.6);
            });
            if (graph is null) throw new MediaException("There is no picture in the selected part.");
            graph.Push(null);

            AVStream* stream = null;
            while (graph.Pull(filtered, out var ended) || !ended)
            {
                cancel.ThrowIfCancellationRequested();
                if (filtered->width == 0) continue;
                if (codec is null)
                {
                    var encoder = Ffmpeg.Check(ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_GIF), "GIF");
                    codec = ffmpeg.avcodec_alloc_context3(encoder);
                    codec->width = filtered->width;
                    codec->height = filtered->height;
                    codec->pix_fmt = (AVPixelFormat)filtered->format;
                    codec->time_base = graph.TimeBase;
                    Ffmpeg.Check(ffmpeg.avcodec_open2(codec, encoder, null), "Could not start the GIF");
                    AVFormatContext* created;
                    Ffmpeg.Check(ffmpeg.avformat_alloc_output_context2(&created, null, "gif", target), "Could not create the file");
                    format = created;
                    stream = ffmpeg.avformat_new_stream(format, null);
                    ffmpeg.avcodec_parameters_from_context(stream->codecpar, codec);
                    stream->time_base = codec->time_base;
                    Ffmpeg.Check(ffmpeg.avio_open(&format->pb, target, ffmpeg.AVIO_FLAG_WRITE), "Could not create the file");
                    Ffmpeg.Check(ffmpeg.avformat_write_header(format, null), "Could not start the file");
                }
                Send(filtered);
                progress?.Report(Math.Clamp(0.6 + 0.4 * Ffmpeg.Seconds(filtered->pts, graph.TimeBase) / (options.End - options.Start), 0, 1));
            }
            if (codec is null) throw new MediaException("There is no picture in the selected part.");
            Send(null);
            Ffmpeg.Check(ffmpeg.av_write_trailer(format), "Could not finish the GIF");

            void Send(AVFrame* picture)
            {
                Ffmpeg.Check(ffmpeg.avcodec_send_frame(codec, picture), "Could not write the GIF");
                while (ffmpeg.avcodec_receive_packet(codec, packet) >= 0)
                {
                    ffmpeg.av_packet_rescale_ts(packet, codec->time_base, stream->time_base);
                    Ffmpeg.Check(ffmpeg.av_interleaved_write_frame(format, packet), "Could not write the GIF");
                }
            }
        }
        finally
        {
            if (format is not null)
            {
                ffmpeg.avio_closep(&format->pb);
                ffmpeg.avformat_free_context(format);
            }
            Ffmpeg.Free(codec);
            Ffmpeg.Free(packet);
            Ffmpeg.Free(frame);
            Ffmpeg.Free(filtered);
            graph?.Dispose();
        }
    }

    /// <summary>Decodes everything inside the selection, in file order.</summary>
    private static void Decode(MediaReader reader, ExportOptions options, bool video, bool sound, AVFrame* frame, CancellationToken cancel, Action<bool, double> each)
    {
        reader.Seek(options.Start);
        // Until the first picture arrives there is half a frame of slack, so that the chosen frame itself is included.
        var slack = reader.Details.FrameRate > 0 ? 0.5 / reader.Details.FrameRate : 0.005;
        var active = new HashSet<int>();
        if (video) active.Add(reader.VideoStream);
        if (sound) active.Add(reader.AudioStream);
        while (active.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var packet = reader.ReadPacket();
            if (packet is null)
            {
                foreach (var stream in active.ToArray()) { reader.Send(stream, null); Take(stream); }
                return;
            }
            var from = packet->stream_index;
            if (active.Contains(from)) reader.Send(from, packet);
            Ffmpeg.Free(packet);
            if (active.Contains(from)) Take(from);
        }

        void Take(int stream)
        {
            while (reader.Receive(stream, frame, out _))
            {
                var time = reader.Time(frame, stream);
                if (double.IsNaN(time)) continue;
                if (time >= options.End) { active.Remove(stream); return; }
                var isVideo = stream == reader.VideoStream;
                if (isVideo ? time >= options.Start - slack : time + frame->nb_samples / (double)Math.Max(1, frame->sample_rate) > options.Start) each(isVideo, time);
            }
        }
    }
}
