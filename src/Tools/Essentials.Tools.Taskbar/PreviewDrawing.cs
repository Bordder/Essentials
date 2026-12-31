using System.Windows;
using System.Windows.Media;

namespace Essentials.Tools.Taskbar;

/// <summary>A small drawing of the screen with the chosen taskbar and Start menu. It is a guide, not a copy of Windows.</summary>
public sealed class PreviewDrawing : FrameworkElement
{
    public static readonly DependencyProperty PreviewProperty = DependencyProperty.Register(nameof(Preview), typeof(Preview), typeof(PreviewDrawing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(PreviewDrawing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Preview? Preview { get => (Preview?)GetValue(PreviewProperty); set => SetValue(PreviewProperty, value); }
    public Brush? Accent { get => (Brush?)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    private static readonly Brush Desk = Frozen(Color.FromRgb(0x4A, 0x6B, 0x7C));
    private static readonly Brush DarkBar = Frozen(Color.FromRgb(0x20, 0x24, 0x28)), LightBar = Frozen(Color.FromRgb(0xEE, 0xF2, 0xF4));
    private static readonly Brush OnDark = Frozen(Color.FromRgb(0xD5, 0xDB, 0xE0)), OnLight = Frozen(Color.FromRgb(0x4A, 0x52, 0x59));

    protected override void OnRender(DrawingContext drawing)
    {
        if (Preview is not { } p || ActualWidth < 40 || ActualHeight < 40) return;
        var screen = new Rect(0, 0, ActualWidth, ActualHeight);
        drawing.PushClip(new RectangleGeometry(screen, 8, 8));
        drawing.DrawRectangle(Desk, null, screen);

        var upright = p.Edge is 0 or 2;
        var thick = p.Small ? 11d : 16d;
        var bar = p.Edge switch
        {
            0 => new Rect(0, 0, thick, screen.Height),
            1 => new Rect(0, 0, screen.Width, thick),
            2 => new Rect(screen.Width - thick, 0, thick, screen.Height),
            _ => new Rect(0, screen.Height - thick, screen.Width, thick),
        };
        var ink = p.Dark ? OnDark : OnLight;
        var fill = p.Dark ? p.Accent ? Accent ?? DarkBar : DarkBar : LightBar;
        if (p.Dark && p.Accent) ink = DarkBar;

        drawing.PushOpacity(p.AutoHide ? 0.35 : p.Opacity / 100d);
        drawing.DrawRectangle(fill, null, bar);
        var start = DrawButtons(drawing, p, bar, upright, ink);
        drawing.Pop();
        DrawStart(drawing, p, screen, bar, start, fill, ink);
        drawing.Pop();
    }

    /// <summary>Draws the buttons and returns where Start sits along the bar.</summary>
    private static double DrawButtons(DrawingContext drawing, Preview p, Rect bar, bool upright, Brush ink)
    {
        var icon = p.Small ? 6d : 8d;
        const double gap = 5;
        var search = p.Search switch { 0 => 0, 1 => icon, _ when upright => icon, 3 => icon * 3, _ => icon * 5 };
        var widths = new List<double> { icon };
        if (search > 0) widths.Add(search);
        if (p.TaskView) widths.Add(icon);
        widths.AddRange([icon, icon, icon]);

        var length = upright ? bar.Height : bar.Width;
        var total = widths.Sum() + gap * (widths.Count - 1);
        var first = p.Centred ? (length - total) / 2 : 6;
        var at = first;
        for (var i = 0; i < widths.Count; i++)
        {
            Mark(at, widths[i], i == 0 ? 1 : 0.6);
            at += widths[i] + gap;
        }
        Mark(length - 24, 18, 0.6); // the clock
        return first;

        void Mark(double along, double size, double strength)
        {
            var across = ((upright ? bar.Width : bar.Height) - icon) / 2;
            var box = upright ? new Rect(bar.X + across, along, icon, size) : new Rect(along, bar.Y + across, size, icon);
            drawing.PushOpacity(strength);
            drawing.DrawRoundedRectangle(ink, null, box, 1.5, 1.5);
            drawing.Pop();
        }
    }

    private static void DrawStart(DrawingContext drawing, Preview p, Rect screen, Rect bar, double start, Brush fill, Brush ink)
    {
        var upright = p.Edge is 0 or 2;
        var width = p.StartSize switch { 1 => 62d, 2 => 104d, _ => 80d };
        var height = Math.Min(screen.Height - (upright ? 0 : bar.Height) - 10, p.StartSize switch { 1 => 70d, 2 => 104d, _ => 86d });
        var x = p.Edge switch
        {
            0 => bar.Right + 5,
            2 => bar.Left - width - 5,
            _ => p.Centred ? (screen.Width - width) / 2 : Math.Max(5, start - 2),
        };
        var y = p.Edge switch
        {
            1 => bar.Bottom + 5,
            3 => bar.Top - height - 5,
            _ => p.Centred ? (screen.Height - height) / 2 : 5,
        };
        drawing.DrawRoundedRectangle(fill, null, new Rect(x, y, width, height), 4, 4);

        var bottom = y + height - (p.UserInfo ? 13 : 5);
        if (p.UserInfo) drawing.DrawEllipse(ink, null, new Point(x + 10, y + height - 7), 3, 3);
        var line = y + 7;
        if (p.Pinned) Dots(2, 6);
        if (p.Recent) Bars(2, width / 2 - 9);
        if (p.AllApps) Bars(9, width - 14);

        void Dots(int rows, double size)
        {
            for (var row = 0; row < rows && line + size <= bottom; row++, line += size + 4)
                for (var left = x + 7; left + size <= x + width - 6; left += size + 5)
                    drawing.DrawRoundedRectangle(ink, null, new Rect(left, line, size, size), 1.5, 1.5);
            line += 2;
        }

        void Bars(int rows, double size)
        {
            drawing.PushOpacity(0.55);
            for (var row = 0; row < rows && line + 3 <= bottom; row++, line += 6)
                for (var left = x + 7; left + size <= x + width - 5; left += size + 4)
                    drawing.DrawRoundedRectangle(ink, null, new Rect(left, line, size, 3), 1, 1);
            drawing.Pop();
            line += 2;
        }
    }

    private static SolidColorBrush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
}
