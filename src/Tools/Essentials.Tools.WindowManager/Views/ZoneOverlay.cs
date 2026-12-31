using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Essentials.Tools.WindowManager.Logic;
using Essentials.Tools.WindowManager.Windows;

namespace Essentials.Tools.WindowManager.Views;

/// <summary>Shows the zones over a screen while a window is being dragged.</summary>
internal sealed class ZoneOverlay : PassiveWindow
{
    private Screen? _screen;
    private IReadOnlyList<PixelRect> _zones = [];
    private int _active = -1;

    public ZoneOverlay() => Title = "Essentials zones";

    public void ShowZones(Screen screen, IReadOnlyList<PixelRect> zones, int active)
    {
        if (IsVisible && screen == _screen && active == _active) return;
        var moved = !IsVisible || screen != _screen;
        (_screen, _zones, _active) = (screen, zones, active);
        if (!IsVisible) Show();
        if (moved) PlaceAt(screen.Area);
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_screen is not { } screen || ActualWidth <= 0) return;
        var scale = ActualWidth / screen.Area.Width;
        var accent = (SolidColorBrush)FindResource("AccentBrush");
        var onAccent = (Brush)FindResource("OnAccentBrush");
        var back = (SolidColorBrush)FindResource("BackBrush");
        var text = (Brush)FindResource("TextBrush");
        var face = new Typeface((FontFamily)FindResource("DisplayFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        for (var i = 0; i < _zones.Count; i++)
        {
            var zone = _zones[i];
            var rect = new Rect((zone.X - screen.Area.X) * scale, (zone.Y - screen.Area.Y) * scale, zone.Width * scale, zone.Height * scale);
            rect.Inflate(-Math.Min(3, rect.Width / 4), -Math.Min(3, rect.Height / 4));
            var active = i == _active;
            var fill = new SolidColorBrush(active ? accent.Color : back.Color) { Opacity = active ? 0.8 : 0.6 };
            drawing.DrawRoundedRectangle(fill, new Pen(accent, 2), rect, 8, 8);
            var number = new FormattedText((i + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, face, 48, active ? onAccent : text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            drawing.DrawText(number, new Point(rect.X + (rect.Width - number.Width) / 2, rect.Y + (rect.Height - number.Height) / 2));
        }
    }
}
