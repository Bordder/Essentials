namespace Essentials.Telemetry;

public sealed record Finding(string Title, string Detail);

/// <summary>Plain rules that name what holds a PC back. Each needs the problem to last, not to spike.</summary>
public static class Diagnosis
{
    public const int MinimumSamples = 30;

    public static IReadOnlyList<Finding> Of(IReadOnlyList<KeyFigures> samples)
    {
        if (samples.Count < MinimumSamples)
            return [new("Not enough data yet", $"Play for at least {MinimumSamples} seconds while this is running.")];

        var found = new List<Finding>();

        if (Share(s => s.GpuLoad >= 94) > 0.6)
            found.Add(new("The graphics card is the limit", "It was full most of the time. That is normal in games. Lower the resolution or graphics settings for more FPS."));
        else if (Share(s => s.GpuLoad is > 25 and < 85 && (s.BusiestCoreLoad >= 95 || s.CpuLoad >= 90)) > 0.5)
            found.Add(new("The processor is the limit", "The graphics card was waiting for it. Lower crowd, physics or view distance settings, and close other programs. A lower resolution will not help. A frame rate cap can look the same."));

        var slowed = ClockLossFromHeat(samples);
        if (slowed > 0.07)
            found.Add(new("Heat is slowing the processor", $"Its clock was about {slowed:P0} lower when it passed 95 °C. Check the cooler, its dust and the case airflow."));
        else if (Share(s => s.CpuTemperature >= 90) > 0.3)
            found.Add(new("The processor runs hot", "It was over 90 °C for a good part of the time. The clock held up, so this is a warning and not a slowdown."));
        if (Share(s => s.GpuTemperature >= 85) > 0.3)
            found.Add(new("The graphics card runs hot", "It was over 85 °C for a good part of the time. Most cards slow down a little from there. Check its fans and the case airflow."));
        if (Share(s => s.MemoryTotal > 0 && s.MemoryUsed / s.MemoryTotal >= 0.92) > 0.3)
            found.Add(new("Memory is nearly full", "Windows then moves data to the drive, which causes stutter. Close other programs, or add memory."));
        if (Share(s => s.VideoMemoryTotal > 0 && s.VideoMemoryUsed / s.VideoMemoryTotal >= 0.95) > 0.3)
            found.Add(new("Video memory is nearly full", "This causes stutter and blurry textures. Lower the texture quality first."));

        if (found.Count == 0 && samples.All(s => s.GpuLoad is null))
            return [new("Can't tell what the limit is", "This PC doesn't report how busy its graphics card is.")];
        return found.Count > 0 ? found : [new("Nothing looks held back", "No part was full or too hot for long.")];

        double Share(Func<KeyFigures, bool> test) => (double)samples.Count(test) / samples.Count;
    }

    private static double ClockLossFromHeat(IReadOnlyList<KeyFigures> samples)
    {
        var busy = samples.Where(s => s is { CpuClock: > 0, CpuTemperature: not null, CpuLoad: > 30 }).ToArray();
        var hot = busy.Where(s => s.CpuTemperature >= 95).ToArray();
        var cooler = busy.Where(s => s.CpuTemperature < 90).ToArray();
        if (hot.Length < 5 || cooler.Length < 5) return 0;
        return 1 - hot.Average(s => s.CpuClock!.Value) / cooler.Average(s => s.CpuClock!.Value);
    }
}
