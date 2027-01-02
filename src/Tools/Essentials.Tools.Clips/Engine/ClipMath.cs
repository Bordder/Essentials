using System.Globalization;

namespace Essentials.Tools.Clips.Engine;

public enum ClipQuality { Good, High, Best }

/// <summary>How to encode a clip so that it stays under a file size. The height is for an upright picture; 0 frames keeps the clip's own.</summary>
public sealed record FitPlan(long VideoRate, long AudioRate, int Height, int Fps)
{
    /// <summary>Below this there is nothing worth looking at.</summary>
    public bool IsPossible => VideoRate >= 60_000;
}

/// <summary>Sizes, bit rates and names. No FFmpeg here.</summary>
public static class ClipMath
{
    /// <summary>
    /// The size to record at: no taller than <paramref name="maxHeight"/> (0 keeps the original),
    /// same shape, and even, because video encoders need that.
    /// </summary>
    public static (int Width, int Height) Scale(int width, int height, int maxHeight)
    {
        if (maxHeight > 0 && height > maxHeight)
        {
            width = (int)Math.Round(width * (double)maxHeight / height);
            height = maxHeight;
        }
        return (Math.Max(2, width & ~1), Math.Max(2, height & ~1));
    }

    /// <summary>The size to draw a video at, before turning it, so that it fits the box. Never enlarges.</summary>
    public static (int Width, int Height) Fit(int width, int height, int boxWidth, int boxHeight, int rotation = 0)
    {
        if (rotation is 90 or 270) (boxWidth, boxHeight) = (boxHeight, boxWidth);
        if (boxWidth <= 0 || boxHeight <= 0) return (Math.Max(1, width), Math.Max(1, height));
        var scale = Math.Min(1, Math.Min(boxWidth / (double)width, boxHeight / (double)height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>Bits per second. Newer codecs need fewer for the same picture.</summary>
    public static long BitRate(int width, int height, int fps, ClipQuality quality, VideoCodec codec)
    {
        var perPixel = quality switch { ClipQuality.Good => 0.08, ClipQuality.High => 0.14, _ => 0.25 };
        var saving = codec switch { VideoCodec.Hevc => 0.65, VideoCodec.Av1 => 0.55, _ => 1.0 };
        // Frames at 120 a second are more alike than at 60, so they cost less each.
        var rate = fps <= 60 ? fps : 60 + (fps - 60) * 0.5;
        return Math.Clamp((long)(width * (long)height * rate * perPixel * saving), 1_500_000, 150_000_000);
    }

    /// <summary>The video bit rate that makes a clip come out just under a size limit.</summary>
    public static long BitRateFor(long bytes, double seconds, long audioBitRate) =>
        (long)(bytes * 8 * 0.94 / Math.Max(0.1, seconds)) - audioBitRate;

    /// <summary>
    /// Splits a size limit between picture and sound, and picks the size and frame rate that look best with it.
    /// <paramref name="width"/> and <paramref name="height"/> are as the person sees them, after turning.
    /// </summary>
    public static FitPlan PlanFor(long bytes, double seconds, int width, int height, double fps, bool hasSound, int maxHeight = 0, double scale = 1)
    {
        var total = (long)(BitRateFor(bytes, seconds, 0) * scale);
        // Long clips have little to spend, and there the picture needs it more.
        var audio = hasSound ? Math.Clamp(total / 8, 48_000, 128_000) : 0;
        var video = total - audio;
        var rate = Math.Clamp((int)Math.Round(fps > 0 ? fps : 30), 1, 60);
        var tall = HeightFor(video, width, height, rate);
        // Smooth but blurred is worse than sharp at 30 a second, once the picture gets this small.
        if (rate > 30 && tall < Math.Min(540, height))
        {
            var slow = HeightFor(video, width, height, 30);
            if (slow > tall) (tall, rate) = (slow, 30);
        }
        return new FitPlan(video, audio, maxHeight > 0 ? Math.Min(tall, maxHeight) : tall, rate);
    }

    /// <summary>The tallest picture that still looks decent at a bit rate.</summary>
    public static int HeightFor(long bitRate, int width, int height, double fps)
    {
        foreach (var candidate in new[] { height, 1080, 720, 540, 480, 360, 240 })
        {
            if (candidate > height) continue;
            var pixels = candidate * (candidate * (double)width / height);
            if (bitRate / (pixels * Math.Min(fps, 60)) >= 0.035) return candidate;
        }
        return Math.Min(height, 240);
    }

    /// <summary>How long to wait before starting clipping again: 2, 4, 8 seconds and so on, up to a minute.</summary>
    public static TimeSpan RetryWait(int attempt) => TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Max(1, attempt))));

    /// <summary>A round length in words, such as "15 sec" or "2 min".</summary>
    public static string Length(int seconds) => seconds % 60 == 0 && seconds > 0 ? $"{seconds / 60} min" : $"{seconds} sec";

    public static string Clock(double seconds, bool tenths = false)
    {
        var time = TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Max(0, seconds) : 0);
        if (tenths) time = TimeSpan.FromMilliseconds(Math.Floor(time.TotalMilliseconds / 100) * 100);
        var text = time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes}:{time.Seconds:00}";
        return tenths ? $"{text}.{time.Milliseconds / 100}" : text;
    }

    public static string Bytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1) { value /= 1024; unit++; }
        return value.ToString(value < 10 && unit > 0 ? "0.0" : "0", CultureInfo.CurrentCulture) + " " + units[unit];
    }

    /// <summary>A size limit the way chat apps write it: 20 MB is 20,000,000 bytes, the smaller of the two meanings.</summary>
    public static string Limit(long bytes) => (bytes / 1_000_000.0).ToString("0.#", CultureInfo.CurrentCulture) + " MB";

    /// <summary>"Rocket League 2026-12-30 21.45.10.mp4", with a number added if that exists.</summary>
    public static string NewPath(string folder, string name, DateTime now, string extension = ".mp4")
    {
        var stamp = now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
        return Unused(Path.Combine(folder, $"{CleanName(name, "Clip")} {stamp}{extension}"));
    }

    public static string CleanName(string name, string fallback)
    {
        const string bad = "<>:\"/\\|?*";
        var clean = new string([.. name.Where(c => c >= ' ' && !bad.Contains(c))]).Trim().TrimEnd('.');
        if (clean.Length > 60) clean = clean[..60].Trim();
        return clean.Length == 0 ? fallback : clean;
    }

    public static string Unused(string path)
    {
        if (!File.Exists(path)) return path;
        var stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
        for (var i = 2; ; i++)
        {
            var next = $"{stem} ({i}){Path.GetExtension(path)}";
            if (!File.Exists(next)) return next;
        }
    }
}
