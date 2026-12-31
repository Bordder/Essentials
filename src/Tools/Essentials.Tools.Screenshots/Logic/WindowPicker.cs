namespace Essentials.Tools.Screenshots;

public static class WindowPicker
{
    /// <summary>
    /// What a click captures: the frontmost window under the pointer, or the whole screen when there is none.
    /// Windows come front to back. Parts outside the screens are cut off.
    /// </summary>
    public static PixelRect Pick(int x, int y, IReadOnlyList<PixelRect> windows, IReadOnlyList<PixelRect> screens, PixelRect desktop)
    {
        foreach (var window in windows)
            if (window.Contains(x, y)) return window.Intersect(desktop);
        foreach (var screen in screens)
            if (screen.Contains(x, y)) return screen;
        return desktop;
    }
}
