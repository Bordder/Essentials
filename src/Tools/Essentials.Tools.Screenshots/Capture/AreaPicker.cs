using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Essentials.Tools.Screenshots;

/// <summary>
/// Freezes the desktop picture on every screen and lets the person drag an area or click a window.
/// There is one window per screen, because screens can have different scaling. They share one selection.
/// </summary>
public sealed class AreaPicker
{
    private const string CaptureHint = "Drag an area or click a window.   A: everything   C: copy colour   Arrows: fine move   Esc: cancel";

    private readonly Desktop _desktop;
    private readonly TaskCompletionSource<PixelRect?> _result = new();
    private readonly List<PickerWindow> _windows = [];
    private (int X, int Y) _pointer = Desktop.Pointer;
    private (int X, int Y)? _anchor;
    private bool _dragged;
    private string? _copied;

    private readonly string _hint;

    private AreaPicker(Desktop desktop, string hint) => (_desktop, _hint) = (desktop, hint);

    /// <summary>Returns the chosen area in desktop coordinates, or null when cancelled.</summary>
    public static Task<PixelRect?> PickAsync(Desktop desktop, string hint = CaptureHint)
    {
        var picker = new AreaPicker(desktop, hint);
        try
        {
            foreach (var screen in desktop.Screens) picker._windows.Add(new PickerWindow(picker, screen));
            foreach (var window in picker._windows) window.Show();
        }
        catch
        {
            picker.Finish(null);
            throw;
        }
        var (x, y) = picker._pointer;
        var first = picker._windows.Find(w => w.Screen.Contains(x, y)) ?? picker._windows[0];
        picker.Focus(first);
        // Asked again once it is on screen, because Windows may be busy hiding the app's own window until then.
        first.ContentRendered += (_, _) => picker.Focus(first);
        return picker._result.Task;
    }

    private PixelRect Selection => _anchor is { } anchor && _dragged
        ? PixelRect.FromDrag(anchor.X, anchor.Y, _pointer.X, _pointer.Y).Intersect(_desktop.Bounds)
        : WindowPicker.Pick(_pointer.X, _pointer.Y, _desktop.Windows, _desktop.Screens, _desktop.Bounds);

    private void Focus(PickerWindow window)
    {
        if (_result.Task.IsCompleted) return;
        window.Activate();
        Native.SetForegroundWindow(new WindowInteropHelper(window).Handle);
        window.Focus();
    }

    private void Finish(PixelRect? area)
    {
        if (!_result.TrySetResult(area)) return;
        foreach (var window in _windows) window.Close();
    }

    private void PointerMoved()
    {
        var before = _pointer;
        _pointer = Desktop.Pointer;
        if (_pointer == before) return;
        if (_anchor is { } anchor)
        {
            if (Keyboard.IsKeyDown(Key.Space) && _dragged)
                _anchor = (anchor.X + _pointer.X - before.X, anchor.Y + _pointer.Y - before.Y);
            // A hand shakes a little on a click, so a tiny move is still a click on a window.
            else if (Math.Abs(_pointer.X - anchor.X) > 3 || Math.Abs(_pointer.Y - anchor.Y) > 3) _dragged = true;
        }
        _copied = null;
        Redraw();
    }

    private void Redraw()
    {
        foreach (var window in _windows) window.Layer.InvalidateVisual();
    }

    private void OnKey(KeyEventArgs e)
    {
        e.Handled = true;
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        switch (e.Key)
        {
            case Key.Escape: Finish(null); break;
            case Key.Enter: Finish(Selection); break;
            case Key.A: Finish(_desktop.Bounds); break;
            case Key.C: CopyColour(); break;
            case Key.Left: Nudge(-step, 0); break;
            case Key.Right: Nudge(step, 0); break;
            case Key.Up: Nudge(0, -step); break;
            case Key.Down: Nudge(0, step); break;
        }
    }

    private void Nudge(int dx, int dy)
    {
        Native.SetCursorPos(_pointer.X + dx, _pointer.Y + dy);
        PointerMoved();
    }

    private string ColourText()
    {
        var x = Math.Clamp(_pointer.X - _desktop.Bounds.X, 0, _desktop.Bounds.Width - 1);
        var y = Math.Clamp(_pointer.Y - _desktop.Bounds.Y, 0, _desktop.Bounds.Height - 1);
        var colour = _desktop.Shot.ColourAt(x, y);
        return $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
    }

    private void CopyColour()
    {
        try
        {
            Clipboard.SetText(ColourText());
            _copied = "Copied";
        }
        catch (System.Runtime.InteropServices.ExternalException) { _copied = "Clipboard busy"; }
        Redraw();
    }

    private sealed class PickerWindow : Window
    {
        private const int DpiMessage = 0x02E0;
        private readonly AreaPicker _picker;

        public PickerWindow(AreaPicker picker, PixelRect screen)
        {
            _picker = picker;
            Screen = screen;
            Title = "Choose what to capture";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Background = Brushes.Black;
            Cursor = Cursors.Cross;
            Focusable = true;
            FocusVisualStyle = null;
            UseLayoutRounding = true;
            Layer = new PickerLayer(picker, this);
            var root = new System.Windows.Controls.Grid();
            root.Children.Add(new FrozenScreen(picker._desktop, this));
            root.Children.Add(Layer);
            Content = root;

            SourceInitialized += (_, _) =>
            {
                HwndSource.FromHwnd(Handle)!.AddHook(OnMessage);
                var none = 1;
                _ = Native.DwmSetNumber(Handle, Native.NoTransitions, ref none, 4);
                Place();
            };
            // The first placement can move the window to a screen with other scaling, which resizes it.
            Loaded += (_, _) => Place();
            Deactivated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (!picker._windows.Any(w => w.IsActive)) picker.Finish(null);
            });
            Closed += (_, _) => picker.Finish(null);
        }

        public PixelRect Screen { get; }
        public PickerLayer Layer { get; }
        public double PixelScale => VisualTreeHelper.GetDpi(this).DpiScaleX;
        private nint Handle => new WindowInteropHelper(this).Handle;

        private void Place() => Native.SetWindowPos(Handle, Native.Topmost, Screen.X, Screen.Y, Screen.Width, Screen.Height, Native.NoActivate);

        private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
        {
            if (message == DpiMessage) Dispatcher.BeginInvoke(DispatcherPriority.Send, Place);
            return 0;
        }

        protected override void OnMouseMove(MouseEventArgs e) => _picker.PointerMoved();
        protected override void OnKeyDown(KeyEventArgs e) => _picker.OnKey(e);

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _picker.PointerMoved();
            _picker._anchor = _picker._pointer;
            _picker._dragged = false;
            CaptureMouse();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (_picker._anchor is null) return;
            _picker.PointerMoved();
            var area = _picker.Selection;
            ReleaseMouseCapture();
            _picker.Finish(area);
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => _picker.Finish(null);
    }

    /// <summary>The still picture. It is drawn once, so moving the selection stays quick on large screens.</summary>
    private sealed class FrozenScreen : FrameworkElement
    {
        private readonly ImageSource _image;
        private readonly PickerWindow _owner;

        public FrozenScreen(Desktop desktop, PickerWindow owner)
        {
            _owner = owner;
            _image = desktop.Crop(owner.Screen).Bitmap;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        }

        protected override void OnRender(DrawingContext dc) =>
            dc.DrawImage(_image, new Rect(0, 0, _owner.Screen.Width / _owner.PixelScale, _owner.Screen.Height / _owner.PixelScale));

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateVisual();
    }

    private sealed class PickerLayer : FrameworkElement
    {
        private readonly AreaPicker _picker;
        private readonly PickerWindow _owner;

        private const int LensPixels = 15;
        private const double LensZoom = 8, LensSize = LensPixels * LensZoom, LensGap = 22, LabelHeight = 40;

        private static readonly Brush Shade = Frozen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)));
        private static readonly Brush Panel = Frozen(new SolidColorBrush(Color.FromArgb(235, 22, 25, 28)));
        private static readonly Brush Accent = Frozen(new SolidColorBrush(Color.FromRgb(0xF5, 0xC5, 0x18)));
        private static readonly Pen Border = Frozen(new Pen(Accent, 2));
        private static readonly Pen LensEdge = Frozen(new Pen(Brushes.White, 1));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        public PickerLayer(AreaPicker picker, PickerWindow owner)
        {
            _picker = picker;
            _owner = owner;
            // The lens has to show hard pixels.
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        }

        private static T Frozen<T>(T item) where T : Freezable
        {
            item.Freeze();
            return item;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var scale = _owner.PixelScale;
            var all = new Rect(0, 0, _owner.Screen.Width / scale, _owner.Screen.Height / scale);
            var selection = _picker.Selection;
            var here = selection.Intersect(_owner.Screen);
            var hole = here.IsEmpty ? Rect.Empty : ToLocal(here, scale);

            var shade = hole.IsEmpty
                ? (Geometry)new RectangleGeometry(all)
                : new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(hole));
            dc.DrawGeometry(Shade, null, shade);
            if (!hole.IsEmpty)
            {
                // Outside the selection, so the line never covers what will be captured.
                dc.PushClip(new RectangleGeometry(all));
                dc.DrawRectangle(null, Border, hole == all ? Rect.Inflate(hole, -1, -1) : Rect.Inflate(hole, 1, 1));
                dc.Pop();
            }

            if (!_owner.Screen.Contains(_picker._pointer.X, _picker._pointer.Y)) return;
            DrawLens(dc, all, scale, selection);
            if (_picker._anchor is null) DrawHint(dc, _picker._hint, all, scale);
        }

        private Rect ToLocal(PixelRect area, double scale) => new(
            (area.X - _owner.Screen.X) / scale, (area.Y - _owner.Screen.Y) / scale, area.Width / scale, area.Height / scale);

        private void DrawLens(DrawingContext dc, Rect all, double scale, PixelRect selection)
        {
            var x = (_picker._pointer.X - _owner.Screen.X) / scale;
            var y = (_picker._pointer.Y - _owner.Screen.Y) / scale;
            var left = x + LensGap + LensSize > all.Right ? x - LensGap - LensSize : x + LensGap;
            var top = y + LensGap + LensSize + LabelHeight > all.Bottom ? y - LensGap - LensSize - LabelHeight : y + LensGap;
            var box = new Rect(left, top, LensSize, LensSize + LabelHeight);
            var lens = new Rect(left, top, LensSize, LensSize);
            dc.DrawRectangle(Panel, LensEdge, box);

            // The lens shows true pixels, cut at the edge of the desktop.
            const int reach = LensPixels / 2;
            var shot = _picker._desktop.Shot;
            var wanted = new PixelRect(_picker._pointer.X - _picker._desktop.Bounds.X - reach, _picker._pointer.Y - _picker._desktop.Bounds.Y - reach, LensPixels, LensPixels);
            var seen = wanted.Intersect(shot.Bounds);
            if (!seen.IsEmpty)
            {
                var brush = new ImageBrush(shot.Bitmap)
                {
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(seen.X, seen.Y, seen.Width, seen.Height),
                    Stretch = Stretch.Fill,
                };
                dc.DrawRectangle(brush, null, new Rect(
                    left + (seen.X - wanted.X) * LensZoom, top + (seen.Y - wanted.Y) * LensZoom, seen.Width * LensZoom, seen.Height * LensZoom));
            }
            var centre = new Rect(left + reach * LensZoom, top + reach * LensZoom, LensZoom, LensZoom);
            dc.DrawRectangle(null, new Pen(Brushes.Black, 3), centre);
            dc.DrawRectangle(null, new Pen(Accent, 1.5), centre);

            var size = Text($"{selection.Width} x {selection.Height}", 13, Brushes.White, scale);
            dc.DrawText(size, new Point(left + (LensSize - size.Width) / 2, lens.Bottom + 3));
            var colour = Text(_picker._copied ?? _picker.ColourText(), 11, Brushes.LightGray, scale);
            dc.DrawText(colour, new Point(left + (LensSize - colour.Width) / 2, lens.Bottom + 21));
        }

        private static void DrawHint(DrawingContext dc, string hint, Rect all, double scale)
        {
            var text = Text(hint, 13, Brushes.White, scale);
            var box = new Rect((all.Width - text.Width) / 2 - 16, 24, text.Width + 32, text.Height + 16);
            dc.DrawRoundedRectangle(Panel, null, box, 6, 6);
            dc.DrawText(text, new Point(box.X + 16, box.Y + 8));
        }

        private static FormattedText Text(string text, double size, Brush brush, double scale) =>
            new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush, scale);
    }
}
