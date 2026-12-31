using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Essentials.Tools.WindowManager.Logic;

namespace Essentials.Tools.WindowManager.Views;

/// <summary>Draws a layout. When it is editable, zones can be selected and the lines between them dragged.</summary>
public sealed class ZoneMap : FrameworkElement
{
    private const double GrabDistance = 6;
    private const double KeyStep = 0.01;

    public static readonly DependencyProperty LayoutProperty = DependencyProperty.Register(nameof(Layout), typeof(ZoneLayout), typeof(ZoneMap),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsEditableProperty = DependencyProperty.Register(nameof(IsEditable), typeof(bool), typeof(ZoneMap),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((ZoneMap)d).UseColours((bool)e.NewValue)));
    public static readonly DependencyProperty LineProperty = Themed(nameof(Line));
    public static readonly DependencyProperty FillProperty = Themed(nameof(Fill));
    public static readonly DependencyProperty TextProperty = Themed(nameof(Text));
    public static readonly DependencyProperty AccentProperty = Themed(nameof(Accent));
    public static readonly DependencyProperty OnAccentProperty = Themed(nameof(OnAccent));

    private Divider? _dragging;
    private double _draggedFrom;
    private int _selected;

    public ZoneMap()
    {
        FocusVisualStyle = null; // The selected zone gets a stronger outline instead.
        UseColours(editable: false);
        SetResourceReference(TextProperty, "TextBrush");
        SetResourceReference(AccentProperty, "AccentBrush");
        SetResourceReference(OnAccentProperty, "OnAccentBrush");
    }

    public ZoneLayout? Layout { get => (ZoneLayout?)GetValue(LayoutProperty); set => SetValue(LayoutProperty, value); }
    public bool IsEditable { get => (bool)GetValue(IsEditableProperty); set => SetValue(IsEditableProperty, value); }
    public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Text { get => (Brush)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public Brush OnAccent { get => (Brush)GetValue(OnAccentProperty); set => SetValue(OnAccentProperty, value); }

    /// <summary>The screen this stands for, to show sizes in pixels.</summary>
    internal PixelRect Screen { get; set; }
    internal int Gap { get; set; }

    public int Selected
    {
        get => Math.Clamp(_selected, 0, Math.Max(0, (Layout?.Root.Zones().Count ?? 1) - 1));
        set { _selected = value; InvalidateVisual(); SelectionChanged?.Invoke(); }
    }

    public event Action? SelectionChanged;

    /// <summary>A line was moved and let go.</summary>
    public event Action? Edited;

    /// <summary>A zone was double-clicked, or Enter was pressed on it.</summary>
    public event Action? ZoneChosen;

    /// <summary>A thumbnail has no numbers in its zones, so it needs stronger colours to be seen.</summary>
    private void UseColours(bool editable)
    {
        Focusable = editable;
        SetResourceReference(LineProperty, editable ? "LineBrush" : "MutedBrush");
        SetResourceReference(FillProperty, editable ? "RaisedBrush" : "LineBrush");
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext drawing)
    {
        // Without this, the spaces between the zones would not react to the mouse.
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Layout is not { } layout || ActualWidth <= 0 || ActualHeight <= 0) return;

        var zones = layout.Root.Zones();
        var pixels = IsEditable ? layout.Root.PixelZones(Screen, Gap) : [];
        var space = IsEditable ? 3 : 1.5;
        for (var i = 0; i < zones.Count; i++)
        {
            var rect = Area(zones[i]);
            rect.Inflate(-Math.Min(space, rect.Width / 4), -Math.Min(space, rect.Height / 4));
            var selected = IsEditable && i == Selected;
            var outline = selected && IsKeyboardFocused ? new Pen(Text, 2) : new Pen(selected ? Accent : Line, 1);
            drawing.DrawRoundedRectangle(selected ? Accent : Fill, outline, rect, IsEditable ? 6 : 2, IsEditable ? 6 : 2);
            if (!IsEditable) continue;

            var color = selected ? OnAccent : Text;
            var number = Words($"{i + 1}", 26, "DisplayFont", FontWeights.SemiBold, color);
            var size = Words($"{pixels[i].Width} × {pixels[i].Height}", 12, "BodyFont", FontWeights.Normal, color);
            var showSize = size.Width < rect.Width - 8 && number.Height + size.Height < rect.Height - 6;
            var height = number.Height + (showSize ? size.Height : 0);
            if (number.Height > rect.Height || number.Width > rect.Width) continue;
            var top = rect.Y + (rect.Height - height) / 2;
            drawing.DrawText(number, new Point(rect.X + (rect.Width - number.Width) / 2, top));
            if (showSize) drawing.DrawText(size, new Point(rect.X + (rect.Width - size.Width) / 2, top + number.Height));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsEditable) return;
        var at = e.GetPosition(this);
        if (_dragging is { } divider)
        {
            divider.MoveTo(ZoneNode.Magnet(divider.IsVertical ? at.X / ActualWidth : at.Y / ActualHeight));
            InvalidateVisual();
            return;
        }
        Cursor = DividerAt(at) is { } near ? (near.IsVertical ? Cursors.SizeWE : Cursors.SizeNS) : Cursors.Hand;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEditable || Layout is not { } layout) return;
        Focus();
        e.Handled = true;
        var at = e.GetPosition(this);
        if (DividerAt(at) is { } divider)
        {
            (_dragging, _draggedFrom) = (divider, divider.Position);
            CaptureMouse();
            return;
        }
        var zones = layout.Root.Zones();
        for (var i = 0; i < zones.Count; i++)
        {
            if (!Area(zones[i]).Contains(at)) continue;
            Selected = i;
            if (e.ClickCount == 2) ZoneChosen?.Invoke();
            return;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragging is not null) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging is not { } divider) return;
        _dragging = null;
        if (Math.Abs(divider.Position - _draggedFrom) > 1e-9) Edited?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsEditable || Layout is not { } layout) return;
        var step = e.Key switch { Key.Left or Key.Up => -1, Key.Right or Key.Down => 1, _ => 0 };
        if (step != 0 && Keyboard.Modifiers == ModifierKeys.Control) MoveEdge(layout, e.Key is Key.Left or Key.Right, step * KeyStep);
        else if (step != 0 && Keyboard.Modifiers == ModifierKeys.None) Selected = Math.Clamp(Selected + step, 0, layout.Root.Zones().Count - 1);
        else if (e.Key == Key.Enter) ZoneChosen?.Invoke();
        else return;
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }

    /// <summary>Moves the selected zone's right or lower edge, or its other edge at the side of the screen.</summary>
    private void MoveEdge(ZoneLayout layout, bool vertical, double by)
    {
        var zone = layout.Root.Zones()[Selected];
        var (near, far) = vertical ? (zone.X, zone.X + zone.Width) : (zone.Y, zone.Y + zone.Height);
        var middle = vertical ? zone.Y + zone.Height / 2 : zone.X + zone.Width / 2;
        var candidates = layout.Root.Dividers().Where(d => d.IsVertical == vertical
            && middle >= (vertical ? d.Area.Y : d.Area.X) && middle <= (vertical ? d.Area.Y + d.Area.Height : d.Area.X + d.Area.Width)).ToArray();
        var divider = candidates.FirstOrDefault(d => Math.Abs(d.Position - far) < 1e-6) ?? candidates.FirstOrDefault(d => Math.Abs(d.Position - near) < 1e-6);
        if (divider is null) return;
        divider.MoveTo(divider.Position + by);
        InvalidateVisual();
        Edited?.Invoke();
    }

    private Rect Area(Zone zone) =>
        new(zone.X * ActualWidth, zone.Y * ActualHeight, zone.Width * ActualWidth, zone.Height * ActualHeight);

    private Divider? DividerAt(Point at) => Layout?.Root.Dividers()
        .Where(d => Rect.Inflate(Area(d.Area), GrabDistance, GrabDistance).Contains(at))
        .Select(d => (Divider: d, Distance: Math.Abs(d.IsVertical ? at.X - d.Position * ActualWidth : at.Y - d.Position * ActualHeight)))
        .Where(p => p.Distance <= GrabDistance)
        .OrderBy(p => p.Distance).Select(p => p.Divider).FirstOrDefault();

    private FormattedText Words(string text, double size, string font, FontWeight weight, Brush color) => new(text, CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface((FontFamily)FindResource(font), FontStyles.Normal, weight, FontStretches.Normal),
        size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static DependencyProperty Themed(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(ZoneMap),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
}
