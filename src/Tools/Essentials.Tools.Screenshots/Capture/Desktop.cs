using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Essentials.Tools.Screenshots;

/// <summary>
/// Everything on all screens at one moment. The pixels come from the finished desktop image, the same
/// way Print Screen gets them, so nothing here touches the program that drew them.
/// </summary>
public sealed class Desktop
{
    private Desktop(Shot shot, PixelRect bounds, IReadOnlyList<PixelRect> screens, IReadOnlyList<PixelRect> windows, PixelRect? active)
    {
        Shot = shot;
        Bounds = bounds;
        Screens = screens;
        Windows = windows;
        ActiveWindow = active;
    }

    public Shot Shot { get; }

    /// <summary>In desktop coordinates, which go negative left of and above the main screen.</summary>
    public PixelRect Bounds { get; }
    public IReadOnlyList<PixelRect> Screens { get; }

    /// <summary>Front to back.</summary>
    public IReadOnlyList<PixelRect> Windows { get; }
    public PixelRect? ActiveWindow { get; }

    public static (int X, int Y) Pointer
    {
        get
        {
            Native.GetCursorPos(out var point);
            return (point.X, point.Y);
        }
    }

    public PixelRect ScreenUnderPointer()
    {
        var (x, y) = Pointer;
        return WindowPicker.Pick(x, y, [], Screens, Bounds);
    }

    public Shot Crop(PixelRect area) => Shot.Crop(area.Offset(-Bounds.X, -Bounds.Y));

    public static Desktop Take(bool withPointer)
    {
        // SM_XVIRTUALSCREEN and the three after it: left, top, width and height of all screens together.
        var bounds = new PixelRect(Native.GetSystemMetrics(76), Native.GetSystemMetrics(77), Native.GetSystemMetrics(78), Native.GetSystemMetrics(79));
        var shot = new Shot(CopyPixels(bounds, withPointer), bounds.Width, bounds.Height, opaque: true);
        var active = Native.GetForegroundWindow();
        PixelRect? activeArea = active != 0 && active != Native.GetShellWindow() && !Native.IsIconic(active)
            && Frame(active).Intersect(bounds) is { IsEmpty: false } area ? area : null;
        return new Desktop(shot, bounds, FindScreens(), FindWindows(bounds), activeArea);
    }

    private static unsafe byte[] CopyPixels(PixelRect area, bool withPointer)
    {
        var screen = Native.GetDC(0);
        var memory = Native.CreateCompatibleDC(screen);
        nint bitmap = 0, previous = 0;
        try
        {
            var header = new Native.BitmapHeader
            {
                Size = sizeof(Native.BitmapHeader), Width = area.Width, Height = -area.Height, Planes = 1, BitCount = 32,
            };
            bitmap = Native.CreateDIBSection(screen, ref header, 0, out var bits, 0, 0);
            if (bitmap == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            previous = Native.SelectObject(memory, bitmap);
            if (!Native.BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.X, area.Y, Native.CopyWithLayeredWindows))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            if (withPointer) DrawPointer(memory, area);
            _ = Native.GdiFlush();

            var pixels = new byte[area.Width * area.Height * Mosaic.BytesPerPixel];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            // Windows leaves the fourth byte undefined. The blur averages it, so make it opaque.
            for (var i = 3; i < pixels.Length; i += Mosaic.BytesPerPixel) pixels[i] = 255;
            return pixels;
        }
        finally
        {
            if (previous != 0) Native.SelectObject(memory, previous);
            if (bitmap != 0) _ = Native.DeleteObject(bitmap);
            _ = Native.DeleteDC(memory);
            _ = Native.ReleaseDC(0, screen);
        }
    }

    private static unsafe void DrawPointer(nint dc, PixelRect area)
    {
        var info = new Native.CursorInfo { Size = sizeof(Native.CursorInfo) };
        if (!Native.GetCursorInfo(ref info) || info.Flags != 1 || !Native.GetIconInfo(info.Cursor, out var icon)) return;
        Native.DrawIconEx(dc, info.Position.X - icon.HotspotX - area.X, info.Position.Y - icon.HotspotY - area.Y,
            info.Cursor, 0, 0, 0, 0, 3);
        if (icon.Mask != 0) _ = Native.DeleteObject(icon.Mask);
        if (icon.Color != 0) _ = Native.DeleteObject(icon.Color);
    }

    private static unsafe List<PixelRect> FindScreens()
    {
        var screens = new List<PixelRect>();
        var handle = GCHandle.Alloc(screens);
        try { Native.EnumDisplayMonitors(0, 0, &OnScreen, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }
        return screens;
    }

    [UnmanagedCallersOnly]
    private static unsafe int OnScreen(nint monitor, nint dc, Native.Edges* rect, nint data)
    {
        ((List<PixelRect>)GCHandle.FromIntPtr(data).Target!).Add(rect->ToRect());
        return 1;
    }

    private static unsafe List<PixelRect> FindWindows(PixelRect bounds)
    {
        var handles = new List<nint>();
        var handle = GCHandle.Alloc(handles);
        try { Native.EnumWindows(&OnWindow, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }

        var shell = Native.GetShellWindow();
        return [.. handles.Where(window => window != shell && CanPick(window)).Select(Frame).Where(area => !area.Intersect(bounds).IsEmpty)];
    }

    [UnmanagedCallersOnly]
    private static int OnWindow(nint window, nint data)
    {
        ((List<nint>)GCHandle.FromIntPtr(data).Target!).Add(window);
        return 1;
    }

    /// <summary>Leaves out hidden windows and click-through ones, such as a game overlay.</summary>
    private static bool CanPick(nint window)
    {
        if (!Native.IsWindowVisible(window) || Native.IsIconic(window)) return false;
        if ((Native.GetWindowLong(window, Native.ExtendedStyle) & Native.StyleTransparent) != 0) return false;
        return Native.DwmGetNumber(window, Native.Cloaked, out var cloaked, 4) != 0 || cloaked == 0;
    }

    /// <summary>The window without its invisible resize border and shadow.</summary>
    private static unsafe PixelRect Frame(nint window)
    {
        if (Native.DwmGetEdges(window, Native.FrameBounds, out var edges, sizeof(Native.Edges)) != 0)
            Native.GetWindowRect(window, out edges);
        return edges.ToRect();
    }
}
