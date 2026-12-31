namespace Essentials.Tools.WindowManager.Logic;

public static class ZonePicker
{
    private const int Tolerance = 2;

    /// <summary>The zone at this point, or the nearest one.</summary>
    public static int At(IReadOnlyList<PixelRect> zones, int x, int y) =>
        Enumerable.Range(0, zones.Count).MinBy(i => zones[i].DistanceTo(x, y));

    /// <summary>The next or previous zone for a window. Goes on to the next screen after the last zone.</summary>
    /// <param name="counts">How many zones each screen has.</param>
    /// <param name="zones">The zones of the screen that the window is on.</param>
    public static (int Screen, int Zone) Step(IReadOnlyList<int> counts, int screen, IReadOnlyList<PixelRect> zones, PixelRect window, int direction)
    {
        // Only the corner has to match, because some apps refuse the size of their zone and would get stuck.
        for (var i = 0; i < zones.Count; i++)
        {
            if (Math.Abs(zones[i].X - window.X) > Tolerance || Math.Abs(zones[i].Y - window.Y) > Tolerance) continue;
            var next = i + direction;
            if (next >= 0 && next < zones.Count) return (screen, next);
            var other = (screen + direction + counts.Count) % counts.Count;
            return (other, direction > 0 ? 0 : counts[other] - 1);
        }
        var best = Enumerable.Range(0, zones.Count).MaxBy(i => zones[i].OverlapWith(window));
        return (screen, zones[best].OverlapWith(window) > 0 ? best : At(zones, window.X + window.Width / 2, window.Y + window.Height / 2));
    }
}
