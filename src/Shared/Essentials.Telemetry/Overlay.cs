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

/// <summary>Whose frame rate the overlay shows.</summary>
/// <param name="Label">Says whose it is. Null for a full-screen program, where nobody has to ask.</param>
public sealed record FrameSource(LiveFrames? Frames, string? Label)
{
    public const string Desktop = "desktop";

    /// <summary>
    /// Outside games most programs only draw when something changes. The desktop, which Windows draws itself, stands in for one
    /// that is still. It never stands in for a full-screen game, because that would pass off a wrong number as the game's.
    /// </summary>
    public static FrameSource Pick(LiveFrames? app, string? appName, bool fillsScreen, LiveFrames? desktop) =>
        fillsScreen ? new(app, null) : app is not null ? new(app, appName) : new(desktop, Desktop);
}

/// <summary>Turns readings into the overlay's text. The graph is drawn separately.</summary>
public static class OverlayContent
{
    private const int LongestName = 16;

    public static IReadOnlyList<OverlayLine> Build(ICollection<OverlayItem> items, LiveFrames? live, KeyFigures figures, double? warnAt, DateTime? now = null, string? source = null)
    {
        var lines = new List<OverlayLine>();
        // A dash keeps the line in place while a game loads.
        Line("FPS", Frame(OverlayItem.Fps, live?.Fps, "0"), Source());
        Line("1% low", Frame(OverlayItem.Low1, live?.Low1Fps, "0"));
        Line("Frame", Frame(OverlayItem.FrameTime, live?.FrameMs, "0.0 ms"));
        Line("GPU", Value(OverlayItem.GpuLoad, figures.GpuLoad, "0'%'"), Heat(OverlayItem.GpuTemperature, figures.GpuTemperature),
            Value(OverlayItem.GpuPower, figures.GpuPower, "0 W"), Value(OverlayItem.GpuClock, figures.GpuClock, "0 MHz"));
        Line("VRAM", Value(OverlayItem.VideoMemory, figures.VideoMemoryUsed / 1024, "0.0 GB"));
        Line("CPU", Value(OverlayItem.CpuLoad, figures.CpuLoad, "0'%'"), Heat(OverlayItem.CpuTemperature, figures.CpuTemperature),
            Value(OverlayItem.CpuPower, figures.CpuPower, "0 W"), Value(OverlayItem.CpuClock, figures.CpuClock, "0 MHz"));
        Line("RAM", Value(OverlayItem.Memory, figures.MemoryUsed / 1024, "0.0 GB"));
        if (items.Contains(OverlayItem.Time)) Line("Time", new OverlayValue((now ?? DateTime.Now).ToString("t", CultureInfo.CurrentCulture)));
        return lines;

        void Line(string label, params OverlayValue?[] values)
        {
            OverlayValue[] shown = [.. values.OfType<OverlayValue>()];
            if (shown.Length > 0) lines.Add(new OverlayLine(label, shown));
        }

        OverlayValue? Value(OverlayItem item, double? value, string format) =>
            value is { } v && items.Contains(item) ? new OverlayValue(v.ToString(format, CultureInfo.InvariantCulture)) : null;

        OverlayValue? Frame(OverlayItem item, double? value, string format) =>
            Value(item, value, format) ?? (items.Contains(item) ? new OverlayValue("–") : null);

        OverlayValue? Source() => source is null || !items.Contains(OverlayItem.Fps) ? null
            : new OverlayValue(source.Length > LongestName ? $"{source[..(LongestName - 1)]}…" : source);

        OverlayValue? Heat(OverlayItem item, double? value) =>
            Value(item, value, "0°") is { } shown ? shown with { Warn = value >= warnAt } : null;
    }

    public static bool ShouldShow(OverlayWhen when, bool fullScreen, bool antiCheat, bool allowedWithAntiCheat) =>
        (when == OverlayWhen.Always || fullScreen) && (!antiCheat || allowedWithAntiCheat);
}
