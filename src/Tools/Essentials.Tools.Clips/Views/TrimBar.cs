using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Essentials.Tools.Clips.Engine;

namespace Essentials.Tools.Clips.Views;

/// <summary>The timeline: where playback is, and the part that will be saved, with a handle at each end.</summary>
public sealed class TrimBar : FrameworkElement
{
    private const double Side = 10, HandleWidth = 10, Grab = 12, Shortest = 0.1;

    private enum Part { None, Start, End, Playhead }

    private Part _drag;
    private double _duration, _position, _start, _end;

    public double Duration { get => _duration; set { _duration = value; _start = 0; _end = value; InvalidateVisual(); } }
    public double Position { get => _position; set { if (_drag == Part.Playhead || Math.Abs(value - _position) < 0.001) return; _position = value; InvalidateVisual(); } }
    public double Start { get => _start; set { _start = Math.Clamp(value, 0, Math.Max(0, _end - Shortest)); InvalidateVisual(); RangeChanged?.Invoke(); } }
    public double End { get => _end; set { _end = Math.Clamp(value, Math.Min(_duration, _start + Shortest), _duration); InvalidateVisual(); RangeChanged?.Invoke(); } }
    public bool IsDragging => _drag != Part.None;

    /// <summary>The time under the pointer, and whether the drag is finished.</summary>
    public event Action<double, bool>? Scrubbed;
    public event Action? RangeChanged;

    private static readonly DependencyProperty Track = Follow(nameof(Track)), Accent = Follow(nameof(Accent)), OnAccent = Follow(nameof(OnAccent)), Text = Follow(nameof(Text)), Panel = Follow(nameof(Panel));

    private static DependencyProperty Follow(string name) => DependencyProperty.Register(name + "Brush", typeof(Brush), typeof(TrimBar),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public TrimBar()
    {
        Height = 44;
        Focusable = false;
        SetResourceReference(Track, "LineBrush");
        SetResourceReference(Accent, "AccentBrush");
        SetResourceReference(OnAccent, "OnAccentBrush");
        SetResourceReference(Text, "TextBrush");
        SetResourceReference(Panel, "PanelBrush");
    }

    private double X(double time) => Side + (_duration > 0 ? time / _duration : 0) * Math.Max(1, ActualWidth - 2 * Side);
    private double Time(double x) => Math.Clamp((x - Side) / Math.Max(1, ActualWidth - 2 * Side), 0, 1) * _duration;

    protected override void OnRender(DrawingContext drawing)
    {
        Brush Get(DependencyProperty property) => (Brush)GetValue(property);
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // catches the mouse everywhere
        const double top = 8, height = 28;
        drawing.DrawRoundedRectangle(Get(Track), null, new Rect(Side, top, Math.Max(0, ActualWidth - 2 * Side), height), 5, 5);
        var (left, right) = (X(_start), X(_end));
        drawing.PushOpacity(0.45);
        drawing.DrawRectangle(Get(Accent), null, new Rect(left, top, Math.Max(0, right - left), height));
        drawing.Pop();
        Handle(left - HandleWidth);
        Handle(right);
        var at = X(_position);
        drawing.DrawRoundedRectangle(Get(Text), new Pen(Get(Panel), 1), new Rect(at - 2, 1, 4, ActualHeight - 2), 2, 2);

        void Handle(double x)
        {
            drawing.DrawRoundedRectangle(Get(Accent), null, new Rect(x, top - 2, HandleWidth, height + 4), 3, 3);
            drawing.DrawRectangle(Get(OnAccent), null, new Rect(x + HandleWidth / 2 - 0.75, top + 8, 1.5, height - 16));
        }
    }

    private Part Hit(double x)
    {
        var (start, end) = (Math.Abs(x - (X(_start) - HandleWidth / 2)), Math.Abs(x - (X(_end) + HandleWidth / 2)));
        if (Math.Min(start, end) > Grab / 2 + 2) return Part.Playhead;
        return start <= end ? Part.Start : Part.End;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_duration <= 0) return;
        _drag = Hit(e.GetPosition(this).X);
        CaptureMouse();
        Move(e.GetPosition(this).X, false);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        if (_drag == Part.None)
        {
            Cursor = Hit(x) == Part.Playhead ? Cursors.Hand : Cursors.SizeWE;
            ToolTip = ClipMath.Clock(Time(x), true);
        }
        else Move(x, false);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag == Part.None) return;
        Move(e.GetPosition(this).X, true);
        _drag = Part.None;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => _drag = Part.None;

    private void Move(double x, bool done)
    {
        var time = Time(x);
        // The picture follows the handle, so it is clear where the clip will start and end.
        switch (_drag)
        {
            case Part.Start: Start = time; time = _start; break;
            case Part.End: End = time; time = Math.Max(0, _end - 0.02); break;
        }
        _position = time;
        InvalidateVisual();
        Scrubbed?.Invoke(time, done);
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(TrimBar owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() =>
            string.Create(CultureInfo.CurrentCulture, $"Timeline, at {ClipMath.Clock(owner._position)} of {ClipMath.Clock(owner._duration)}. Selected {ClipMath.Clock(owner._start)} to {ClipMath.Clock(owner._end)}");
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Slider;
    }
}
