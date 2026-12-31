namespace Essentials.Telemetry;

/// <summary>What a list of frame times says about how smooth a game was.</summary>
/// <param name="Low1Fps">The frame rate of the slowest 1 percent of frames, averaged.</param>
/// <param name="Low01Fps">The same for the slowest 0.1 percent.</param>
/// <param name="StutterPercent">Share of time spent in frames at least 2.5 times slower than those around them.</param>
public sealed record FrameStats(
    int Frames, double Seconds, double AverageFps, double Low1Fps, double Low01Fps,
    double MedianMs, double P99Ms, double WorstMs, double StutterPercent)
{
    private const int NeighbourWindow = 31;
    private const double StutterFactor = 2.5;

    public static FrameStats? From(IReadOnlyList<double> frameMs)
    {
        if (frameMs.Count == 0) return null;
        var sorted = frameMs.ToArray();
        Array.Sort(sorted);
        var total = sorted.Sum();
        if (total <= 0) return null;
        return new FrameStats(
            sorted.Length, total / 1000, sorted.Length * 1000 / total,
            Low(sorted, 100), Low(sorted, 1000),
            Percentile(sorted, 0.5), Percentile(sorted, 0.99), sorted[^1],
            StutterTime(frameMs) / total * 100);
    }

    /// <summary>The average frame rate of the slowest one in <paramref name="oneIn"/> frames.</summary>
    public static double Low(double[] sorted, int oneIn)
    {
        var count = (sorted.Length + oneIn - 1) / oneIn;
        double sum = 0;
        for (var i = sorted.Length - count; i < sorted.Length; i++) sum += sorted[i];
        return count * 1000 / sum;
    }

    private static double Percentile(double[] sorted, double share) =>
        sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * share) - 1, 0, sorted.Length - 1)];

    /// <summary>Compares each frame with the middle value around it, so a heavier scene is not counted as stutter.</summary>
    private static double StutterTime(IReadOnlyList<double> frames)
    {
        var window = new double[NeighbourWindow];
        double time = 0;
        for (var i = 0; i < frames.Count; i++)
        {
            var from = Math.Max(0, i - NeighbourWindow / 2);
            var length = Math.Min(frames.Count - from, NeighbourWindow);
            for (var j = 0; j < length; j++) window[j] = frames[from + j];
            Array.Sort(window, 0, length);
            if (frames[i] > window[length / 2] * StutterFactor) time += frames[i];
        }
        return time;
    }
}
