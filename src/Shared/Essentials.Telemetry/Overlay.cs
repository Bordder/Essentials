using System.Globalization;

namespace Essentials.Telemetry;

public enum OverlayItem
{
    Fps, Low1, FrameTime, Graph,
    GpuLoad, GpuTemperature, GpuPower, GpuClock, VideoMemory,
    CpuLoad, CpuTemperature, CpuPower, CpuClock,
    Memory, Time,
}

public enum OverlayWhen { FullScreen, Always }

public sealed record OverlayValue(string Text, bool Warn = false);

public sealed record OverlayLine(string Label, IReadOnlyList<OverlayValue> Values);

/// <summary>Turns readings into the overlay's text. The graph is drawn separately.</summary>
public static class OverlayContent
{
    /// <summary>
    /// Whose frame rate to show. Outside games most programs only draw when something changes. The desktop, which Windows draws
    /// itself, stands in for one that is still. It never stands in for a full-screen game, because that would pass off a wrong
    /// number as the game's.
    /// </summary>
    public static LiveFrames? PickFrames(LiveFrames? app, bool fillsScreen, LiveFrames? desktop) => app ?? (fillsScreen ? null : desktop);

    /// <summary>Every chosen item gets a place. One without a reading shows a dash, so nobody has to wonder where it went.</summary>
    public static IReadOnlyList<OverlayLine> Build(ICollection<OverlayItem> items, LiveFrames? live, KeyFigures figures, double? warnAt, DateTime? now = null)
    {
        var lines = new List<OverlayLine>();
        Line("FPS", Value(OverlayItem.Fps, live?.Fps, "0", ""));
        Line("1% low", Value(OverlayItem.Low1, live?.Low1Fps, "0", ""));
        Line("Frame", Value(OverlayItem.FrameTime, live?.FrameMs, "0.0", " ms"));
        Line("GPU", Value(OverlayItem.GpuLoad, figures.GpuLoad, "0", "%"), Heat(OverlayItem.GpuTemperature, figures.GpuTemperature),
            Value(OverlayItem.GpuPower, figures.GpuPower, "0", " W"), Value(OverlayItem.GpuClock, figures.GpuClock, "0", " MHz"));
        Line("VRAM", Value(OverlayItem.VideoMemory, figures.VideoMemoryUsed / 1024, "0.0", " GB"));
        Line("CPU", Value(OverlayItem.CpuLoad, figures.CpuLoad, "0", "%"), Heat(OverlayItem.CpuTemperature, figures.CpuTemperature),
            Value(OverlayItem.CpuPower, figures.CpuPower, "0", " W"), Value(OverlayItem.CpuClock, figures.CpuClock, "0", " MHz"));
        Line("RAM", Value(OverlayItem.Memory, figures.MemoryUsed / 1024, "0.0", " GB"));
        if (items.Contains(OverlayItem.Time)) Line("Time", new OverlayValue((now ?? DateTime.Now).ToString("t", CultureInfo.CurrentCulture)));
        return lines;

        void Line(string label, params OverlayValue?[] values)
        {
            OverlayValue[] shown = [.. values.OfType<OverlayValue>()];
            if (shown.Length > 0) lines.Add(new OverlayLine(label, shown));
        }

        OverlayValue? Value(OverlayItem item, double? value, string format, string unit) =>
            items.Contains(item) ? new OverlayValue((value?.ToString(format, CultureInfo.InvariantCulture) ?? "–") + unit) : null;

        OverlayValue? Heat(OverlayItem item, double? value) =>
            Value(item, value, "0", "°") is { } shown ? shown with { Warn = value >= warnAt } : null;
    }

    /// <summary>The chosen hardware items that have no reading right now, in the order of the enum.</summary>
    public static OverlayItem[] Missing(ICollection<OverlayItem> items, KeyFigures f)
    {
        (OverlayItem Item, double? Value)[] all =
        [
            (OverlayItem.GpuLoad, f.GpuLoad), (OverlayItem.GpuTemperature, f.GpuTemperature), (OverlayItem.GpuPower, f.GpuPower),
            (OverlayItem.GpuClock, f.GpuClock), (OverlayItem.VideoMemory, f.VideoMemoryUsed), (OverlayItem.CpuLoad, f.CpuLoad),
            (OverlayItem.CpuTemperature, f.CpuTemperature), (OverlayItem.CpuPower, f.CpuPower), (OverlayItem.CpuClock, f.CpuClock),
            (OverlayItem.Memory, f.MemoryUsed),
        ];
        return [.. all.Where(a => a.Value is null && items.Contains(a.Item)).Select(a => a.Item)];
    }

    public static bool ShouldShow(OverlayWhen when, bool fullScreen, bool antiCheat, bool allowedWithAntiCheat) =>
        (when == OverlayWhen.Always || fullScreen) && (!antiCheat || allowedWithAntiCheat);
}
