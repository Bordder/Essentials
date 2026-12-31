using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using FFmpeg.AutoGen;

namespace Essentials.Tools.Clips.Engine;

/// <summary>Something FFmpeg could not do, in words that can be shown to the person.</summary>
public sealed class MediaException(string message, int code = 0) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>Finds and loads the FFmpeg libraries, and turns its error codes into exceptions.</summary>
public static unsafe class Ffmpeg
{
    public static readonly int Again = ffmpeg.AVERROR(ffmpeg.EAGAIN);
    public static readonly int EndOfFile = ffmpeg.AVERROR_EOF;

    private static readonly Lock Gate = new();
    private static readonly ConcurrentQueue<string> Recent = new();
    private static av_log_set_callback_callback? _keepAlive;
    private static bool _loaded;

    // Each one needs the ones before it.
    private static readonly string[] Libraries = ["avutil", "swresample", "swscale", "avcodec", "avformat", "avfilter"];
    private static MediaException? _problem;

    public static void Load(string? folder = null)
    {
        lock (Gate)
        {
            if (_loaded) return;
            // Asking again would make Windows show its "part of this app was blocked" message once per clip.
            if (_problem is not null) throw new MediaException(_problem.Message);
            var root = folder ?? FindFolder();
            // Load all of them now. A missing one would otherwise only show up later, in the middle of a recording.
            foreach (var library in Libraries)
            {
                var version = ffmpeg.LibraryVersionMap[library];
                var file = OperatingSystem.IsWindows() ? $"{library}-{version}.dll" : $"lib{library}.so.{version}";
                try { NativeLibrary.Load(Path.Combine(root, file)); }
                catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or FileLoadException)
                {
                    _problem = new MediaException(Explain(file, error.Message));
                    throw _problem;
                }
            }
            ffmpeg.RootPath = root;
            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_WARNING);
            _keepAlive = OnLog;
            ffmpeg.av_log_set_callback(_keepAlive);
            _loaded = true;
        }
    }

    /// <summary>0x800711C7 is Windows' code for a file stopped by Smart App Control or a company's rules.</summary>
    public static string Explain(string file, string reason) => reason.Contains("800711C7", StringComparison.OrdinalIgnoreCase)
        ? $"Windows blocked {file}, a video file that Clips needs, because Essentials isn't signed. This is usually Smart App Control. Clips can't record or play until Windows allows it."
        : $"Clips could not load its video file {file}. Extract the whole Essentials download again. Windows said: {reason}";

    private static string FindFolder()
    {
        var root = AppContext.BaseDirectory;
        var runtime = Path.Combine(root, "runtimes", OperatingSystem.IsWindows() ? "win-x64" : "linux-x64", "native");
        return Directory.Exists(runtime) && Directory.EnumerateFiles(runtime, "*avcodec*").Any() ? runtime : root;
    }

    /// <summary>The last warnings FFmpeg logged. They say far more than its error codes.</summary>
    public static string RecentLog => string.Join(" | ", Recent);

    private static void OnLog(void* source, int level, string format, byte* arguments)
    {
        if (level > ffmpeg.AV_LOG_WARNING) return;
        const int size = 1024;
        var buffer = stackalloc byte[size];
        var prefix = 1;
        ffmpeg.av_log_format_line(source, level, format, arguments, buffer, size, &prefix);
        var line = Marshal.PtrToStringUTF8((nint)buffer)?.Trim();
        if (string.IsNullOrEmpty(line)) return;
        Recent.Enqueue(line);
        while (Recent.Count > 12) Recent.TryDequeue(out _);
    }

    public static int Check(int result, string doing)
    {
        if (result >= 0) return result;
        throw new MediaException($"{doing}: {Describe(result)}", result);
    }

    public static T* Check<T>(T* pointer, string doing) where T : unmanaged
        => pointer is not null ? pointer : throw new MediaException($"{doing}: not available");

    public static string Describe(int code)
    {
        var buffer = stackalloc byte[256];
        ffmpeg.av_strerror(code, buffer, 256);
        return Marshal.PtrToStringUTF8((nint)buffer) ?? $"error {code}";
    }

    public static void SetOptions(void* target, IEnumerable<(string Name, string Value)> options)
    {
        // Encoder options differ between driver generations. A missing one is not worth failing over.
        foreach (var (name, value) in options) ffmpeg.av_opt_set(target, name, value, ffmpeg.AV_OPT_SEARCH_CHILDREN);
    }

    // These load the libraries themselves, because they run in field initialisers, before any constructor.
    public static AVFrame* NewFrame() { Load(); return ffmpeg.av_frame_alloc(); }
    public static AVPacket* NewPacket() { Load(); return ffmpeg.av_packet_alloc(); }

    public static void Free(AVFrame* frame) => ffmpeg.av_frame_free(&frame);
    public static void Free(AVPacket* packet) => ffmpeg.av_packet_free(&packet);
    public static void Free(AVCodecContext* codec) => ffmpeg.avcodec_free_context(&codec);

    public static double Seconds(long value, AVRational timeBase) => value * (double)timeBase.num / timeBase.den;

    public static AVRational Rational(int num, int den) => new() { num = num, den = den };

    public static string Text(byte* text) => text is null ? "" : Marshal.PtrToStringUTF8((nint)text) ?? "";

    public static string? Tag(AVDictionary* tags, string key)
    {
        var entry = ffmpeg.av_dict_get(tags, key, null, 0);
        return entry is null ? null : Text(entry->value);
    }
}
