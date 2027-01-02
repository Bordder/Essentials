using System.Runtime.InteropServices;
using Essentials.Tools.WindowManager.Logic;

namespace Essentials.Tools.WindowManager.Windows;

public enum MoveOutcome { Done, Adjusted, Administrator, NotResponding, Gone, Refused }

/// <param name="Now">Where the window ended up, when it is still there.</param>
public readonly record struct MoveResult(MoveOutcome Outcome, WindowMetrics? Now)
{
    public bool Moved => Outcome is MoveOutcome.Done or MoveOutcome.Adjusted;
}

/// <summary>Moves windows the way Windows itself does, checks where they really ended up, and can undo it.</summary>
internal sealed class WindowMover
{
    private const int MaxUndo = 50;
    private const int PollMs = 15;
    private const int SettleMs = 450;

    internal readonly record struct Before(nint Window, PixelRect Outer, bool Maximised, bool Minimised, Native.WindowPlacement Placement = default);

    private readonly List<Before[]> _undo = [];
    private List<Before>? _group;

    public bool CanUndo => _undo.Count > 0;

    /// <summary>Every move until this is disposed counts as one step to undo.</summary>
    public IDisposable OneStep()
    {
        _group = [];
        return new Step(this);
    }

    public Task<MoveResult> ToAsync(nint window, PixelRect visible) =>
        MoveAsync(window, now => Placement.Visible(now, visible), remember: true);

    public Task<MoveResult> ResizeAsync(nint window, int width, int height, bool contentOnly, Anchor anchor) =>
        MoveAsync(window, now => Placement.Sized(now, width, height, contentOnly, anchor, WorkAreaOf(window)), remember: true);

    public Task<MoveResult> CentreAsync(nint window) =>
        MoveAsync(window, now => Placement.Sized(now, now.Visible.Width, now.Visible.Height, false, Anchor.Centre, WorkAreaOf(window)), remember: true);

    /// <summary>
    /// Moves a window without bringing it to the front, for while a game is being played. Returns how to put it back with
    /// <see cref="PutBackAsync"/>. That is null when nothing changed.
    /// </summary>
    public async Task<(MoveResult Result, Before? Before)> PlaceQuietlyAsync(nint window, PixelRect visible, bool maximised)
    {
        if (!Native.GetWindowRect(window, out var outer)) return (new(MoveOutcome.Gone, null), null);
        var placement = new Native.WindowPlacement { Length = Marshal.SizeOf<Native.WindowPlacement>() };
        Native.GetWindowPlacement(window, ref placement);
        var before = new Before(window, outer.ToPixels(), Native.IsZoomed(window), Native.IsIconic(window), placement);
        // It already fills the right screen. Making it small and big again would only flicker.
        if (maximised && before.Maximised && Desktop.Metrics(window) is { } now
            && Desktop.ScreenOf(window)?.Device == Desktop.ScreenAt(visible.X + visible.Width / 2, visible.Y + visible.Height / 2)?.Device) return (new(MoveOutcome.Done, now), null);
        var result = await MoveAsync(window, m => Placement.Visible(m, visible), remember: false, quiet: true);
        if (result.Moved && maximised) Maximise(window);
        var changed = result.Now is { } after && (after.Outer != before.Outer || before.Maximised || before.Minimised || maximised);
        return (result, changed ? before : null);
    }

    public async Task PutBackAsync(IReadOnlyList<Before> windows)
    {
        foreach (var before in windows.Reverse())
        {
            if (!before.Minimised && !before.Maximised)
            {
                await MoveAsync(before.Window, _ => before.Outer, remember: false, quiet: true);
                continue;
            }
            // This also brings back the size that the window has when it is not maximised.
            const int doNotWait = 4;
            if (!Native.IsWindow(before.Window) || Native.IsHungAppWindow(before.Window)) continue;
            Native.SetWindowPlacement(before.Window, before.Placement with
            {
                Flags = before.Placement.Flags | doNotWait,
                Show = before.Minimised ? Native.SwMinimiseNoActivate : Native.SwMaximise,
            });
        }
    }

    public static void Maximise(nint window) => Native.ShowWindowAsync(window, Native.SwMaximise);

    /// <summary>Puts back the last step. Windows that have closed since are skipped.</summary>
    public async Task<int> UndoAsync()
    {
        if (_undo.Count == 0) return 0;
        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        var count = 0;
        foreach (var before in step.Reverse())
        {
            var result = await MoveAsync(before.Window, _ => before.Outer, remember: false);
            if (!result.Moved) continue;
            count++;
            if (before.Maximised) Maximise(before.Window);
            else if (before.Minimised) Native.ShowWindowAsync(before.Window, Native.SwMinimise);
        }
        return count;
    }

    /// <summary>Keeps a window above the others, or stops doing so.</summary>
    public static MoveOutcome Pin(nint window, bool pinned)
    {
        if (!Native.IsWindow(window)) return MoveOutcome.Gone;
        if (Native.IsHungAppWindow(window)) return MoveOutcome.NotResponding;
        return Native.SetWindowPos(window, pinned ? Native.Topmost : Native.NotTopmost, 0, 0, 0, 0,
            Native.SwpNoMove | Native.SwpNoSize | Native.SwpNoActivate | Native.SwpNoOwnerZOrder | Native.SwpAsync)
            ? MoveOutcome.Done : Failure();
    }

    private static PixelRect WorkAreaOf(nint window) => Desktop.ScreenOf(window)?.WorkArea ?? default;

    /// <param name="plan">Works out the outer rectangle from the window as it is now.</param>
    private async Task<MoveResult> MoveAsync(nint window, Func<WindowMetrics, PixelRect> plan, bool remember, bool quiet = false)
    {
        if (!Native.IsWindow(window)) return new(MoveOutcome.Gone, null);
        if (Native.IsHungAppWindow(window)) return new(MoveOutcome.NotResponding, null);

        var maximised = Native.IsZoomed(window);
        var minimised = Native.IsIconic(window);
        if (maximised || minimised)
        {
            // A minimised window can restore to maximised, so this can take two steps.
            for (var i = 0; i < 2 && (Native.IsZoomed(window) || Native.IsIconic(window)); i++)
            {
                Native.ShowWindowAsync(window, quiet ? Native.SwShowNoActivate : Native.SwRestore);
                await UntilAsync(() => !Native.IsZoomed(window) && !Native.IsIconic(window));
            }
            if (Native.IsZoomed(window) || Native.IsIconic(window)) return new(Native.IsWindow(window) ? MoveOutcome.Refused : MoveOutcome.Gone, null);
        }

        if (Desktop.Metrics(window) is not { } now) return new(MoveOutcome.Gone, null);
        var start = new Before(window, now.Outer, maximised, minimised);

        // Once is enough on one screen. On a screen with other scaling the app resizes itself after it
        // arrives and its borders change, so plan again from what is there now.
        for (var pass = 0; pass < 3; pass++)
        {
            var target = plan(now);
            if (target == now.Outer) break;
            if (!Native.SetWindowPos(window, 0, target.X, target.Y, target.Width, target.Height,
                Native.SwpNoZOrder | Native.SwpNoActivate | Native.SwpNoOwnerZOrder | Native.SwpAsync)) return new(Failure(), now);
            var last = now.Outer;
            await UntilAsync(() => Desktop.Metrics(window) is not { } m || m.Outer == target);
            if (Desktop.Metrics(window) is not { } after) return new(MoveOutcome.Gone, null);
            now = after;
            if (now.Outer == last) break;
        }

        if (remember && (now.Outer != start.Outer || maximised || minimised)) Remember(start);
        var wanted = plan(now);
        return now.Outer == wanted ? new(MoveOutcome.Done, now)
            : now.Outer == start.Outer && !maximised && !minimised ? new(MoveOutcome.Refused, now)
            : new(MoveOutcome.Adjusted, now);
    }

    private static MoveOutcome Failure() => Marshal.GetLastWin32Error() == Native.AccessDenied ? MoveOutcome.Administrator : MoveOutcome.Refused;

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var waited = 0; waited < SettleMs && !done(); waited += PollMs) await Task.Delay(PollMs);
    }

    private void Remember(Before before)
    {
        if (_group is not null) _group.Add(before);
        else Push([before]);
    }

    private void Push(Before[] step)
    {
        _undo.Add(step);
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
    }

    private sealed class Step(WindowMover owner) : IDisposable
    {
        public void Dispose()
        {
            if (owner._group is { Count: > 0 } group) owner.Push([.. group]);
            owner._group = null;
        }
    }
}
