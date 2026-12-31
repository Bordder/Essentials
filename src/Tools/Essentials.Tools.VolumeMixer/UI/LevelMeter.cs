using System.Windows;
using System.Windows.Media;

namespace Essentials.Tools.VolumeMixer.UI;

/// <summary>A thin bar that shows how loud something is right now.</summary>
public sealed class LevelMeter : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = Register<double>(nameof(Level), 0d);
    public static readonly DependencyProperty TrackProperty = Register<Brush?>(nameof(Track), null);
    public static readonly DependencyProperty FillProperty = Register<Brush?>(nameof(Fill), null);

    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        var radius = ActualHeight / 2;
        drawing.DrawRoundedRectangle(Track, null, new Rect(0, 0, ActualWidth, ActualHeight), radius, radius);
        var width = ActualWidth * Math.Clamp(Level, 0, 1);
        if (width >= ActualHeight) drawing.DrawRoundedRectangle(Fill, null, new Rect(0, 0, width, ActualHeight), radius, radius);
    }

    private static DependencyProperty Register<T>(string name, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(LevelMeter),
            new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));
}
