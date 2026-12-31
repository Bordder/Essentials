namespace Essentials.Tools.Clips.Engine;

/// <summary>
/// Puts captured frames on an even grid, such as exactly 60 a second. Frames arrive a little
/// early or late. Rounding each one to the nearest slot would drop one frame and repeat the
/// next whenever they arrive near the edge, which looks like stutter. This gives them slack.
/// </summary>
public sealed class FramePacer(int fps)
{
    private const double Slack = 0.6;
    private const int LongestFill = 2; // seconds; a longer pause was the PC sleeping

    private long _next;

    /// <summary>
    /// Says which slots to write. <paramref name="Fill"/> slots repeat the previous frame, then this frame follows if <paramref name="Use"/>.
    /// </summary>
    public readonly record struct Slots(long First, int Fill, bool Use);

    public Slots Next(double time, bool isRepeat)
    {
        var at = time * fps;
        if (at - _next > LongestFill * fps) _next = (long)at;
        var late = at - _next;
        var fill = late > Slack ? (int)Math.Floor(late + 1 - Slack) : 0;
        var first = _next;
        // A repeat only keeps the clip moving while nothing changes on screen. It never takes the slot of a new frame.
        var use = isRepeat ? fill > 0 : late + Slack >= 0;
        if (isRepeat && fill > 0) fill--;
        _next += fill + (use ? 1 : 0);
        return new Slots(first, fill, use);
    }
}
