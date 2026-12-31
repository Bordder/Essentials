using System.Globalization;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

/// <summary>An FFmpeg filter chain with at most one input and exactly one output.</summary>
public sealed unsafe class FilterGraph : IDisposable
{
    private AVFilterGraph* _graph;
    private readonly AVFilterContext* _source;
    private readonly AVFilterContext* _sink;

    private FilterGraph(string description, string doing)
    {
        _graph = ffmpeg.avfilter_graph_alloc();
        try
        {
            AVFilterInOut* inputs = null, outputs = null;
            Ffmpeg.Check(ffmpeg.avfilter_graph_parse2(_graph, description, &inputs, &outputs), doing);
            ffmpeg.avfilter_inout_free(&inputs);
            ffmpeg.avfilter_inout_free(&outputs);
            Ffmpeg.Check(ffmpeg.avfilter_graph_config(_graph, null), doing);
            _source = Find("in");
            _sink = Find("out");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private AVFilterContext* Find(string label)
    {
        for (var i = 0; i < _graph->nb_filters; i++)
            if (Ffmpeg.Text(_graph->filters[i]->name).EndsWith("@" + label, StringComparison.Ordinal))
                return _graph->filters[i];
        return null;
    }

    /// <summary>A chain that makes its own frames, such as a screen capture.</summary>
    public static FilterGraph FromSource(string chain)
    {
        try { return new($"{chain},buffersink@out", "Could not start the capture"); }
        catch (MediaException error) when (error.Code == ffmpeg.AVERROR(OperatingSystem.IsWindows() ? 40 : 38)) // ENOSYS
        {
            throw new MediaException("Windows' screen capture is not available on this PC. It needs Windows 10 version 2004 or newer.");
        }
    }

    public static FilterGraph ForVideo(AVFrame* like, AVRational timeBase, string chain)
    {
        var aspect = like->sample_aspect_ratio;
        if (aspect.num <= 0 || aspect.den <= 0) aspect = Ffmpeg.Rational(1, 1);
        var source = string.Create(CultureInfo.InvariantCulture,
            $"buffer@in=video_size={like->width}x{like->height}:pix_fmt={like->format}:time_base={timeBase.num}/{timeBase.den}:pixel_aspect={aspect.num}/{aspect.den}:colorspace={(int)like->colorspace}:range={(int)like->color_range}");
        return new FilterGraph($"{source},{chain},buffersink@out", "Could not prepare the video");
    }

    public static FilterGraph ForAudio(AVFrame* like, AVRational timeBase, string chain)
    {
        var name = stackalloc byte[128];
        AVChannelLayout layout = default;
        // Some files only say how many channels there are, not which. Assume the usual order.
        if (like->ch_layout.order == AVChannelOrder.AV_CHANNEL_ORDER_UNSPEC)
            ffmpeg.av_channel_layout_default(&layout, like->ch_layout.nb_channels);
        else ffmpeg.av_channel_layout_copy(&layout, &like->ch_layout);
        ffmpeg.av_channel_layout_describe(&layout, name, 128);
        var format = ffmpeg.av_get_sample_fmt_name((AVSampleFormat)like->format);
        var source = $"abuffer@in=sample_rate={like->sample_rate}:sample_fmt={format}:channel_layout={Ffmpeg.Text(name)}:time_base={timeBase.num}/{timeBase.den}";
        ffmpeg.av_channel_layout_uninit(&layout);
        return new FilterGraph($"{source},{chain},abuffersink@out", "Could not prepare the sound");
    }

    public AVRational TimeBase => ffmpeg.av_buffersink_get_time_base(_sink);
    public int Width => ffmpeg.av_buffersink_get_w(_sink);
    public int Height => ffmpeg.av_buffersink_get_h(_sink);

    /// <summary>Pass null to say that no more frames follow.</summary>
    public void Push(AVFrame* frame) =>
        Ffmpeg.Check(ffmpeg.av_buffersrc_add_frame_flags(_source, frame, 8 /* AV_BUFFERSRC_FLAG_KEEP_REF */), "Could not process a frame");

    /// <summary>False when the chain needs more input, or has ended.</summary>
    public bool Pull(AVFrame* frame, out bool ended)
    {
        ffmpeg.av_frame_unref(frame);
        var result = ffmpeg.av_buffersink_get_frame(_sink, frame);
        ended = result == Ffmpeg.EndOfFile;
        if (ended || result == Ffmpeg.Again) return false;
        Ffmpeg.Check(result, "Could not get a frame");
        return true;
    }

    public void Dispose()
    {
        var graph = _graph;
        ffmpeg.avfilter_graph_free(&graph);
        _graph = null;
    }
}
