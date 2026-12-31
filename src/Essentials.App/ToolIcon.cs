using System.Windows;
using System.Windows.Media;

namespace Essentials.App;

/// <summary>
/// A tool's mark on the shadow board: a solid tile once the tool is built, and a dashed
/// outline of where it will go until then.
/// </summary>
public sealed class ToolIcon : FrameworkElement
{
    private const double GridSize = 24;

    public static readonly DependencyProperty DataProperty = Register<string>(nameof(Data), "");
    public static readonly DependencyProperty IsBuiltProperty = Register<bool>(nameof(IsBuilt), false);
    public static readonly DependencyProperty StrokeProperty = Register<Brush?>(nameof(Stroke), null);
    public static readonly DependencyProperty FillProperty = Register<Brush?>(nameof(Fill), null);
    public static readonly DependencyProperty OnFillProperty = Register<Brush?>(nameof(OnFill), null);

    public string Data { get => (string)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public bool IsBuilt { get => (bool)GetValue(IsBuiltProperty); set => SetValue(IsBuiltProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? OnFill { get => (Brush?)GetValue(OnFillProperty); set => SetValue(OnFillProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0 || Data.Length == 0) return;

        var line = Math.Max(1.5, size / 60);
        var tile = new Rect(line / 2, line / 2, size - line, size - line);
        var radius = size * 0.18;
        if (IsBuilt)
        {
            drawing.DrawRoundedRectangle(Fill, null, tile, radius, radius);
        }
        else
        {
            var dashed = new Pen(Stroke, line) { DashStyle = new DashStyle([3, 2.5], 0), DashCap = PenLineCap.Flat };
            drawing.DrawRoundedRectangle(null, dashed, tile, radius, radius);
        }

        var scale = size * 0.56 / GridSize;
        var offset = (size - GridSize * scale) / 2;
        var pen = new Pen(IsBuilt ? OnFill : Stroke, line * 1.15 / scale)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        };
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, offset, offset));
        drawing.DrawGeometry(null, pen, Geometry.Parse(Data));
        drawing.Pop();
    }

    private static DependencyProperty Register<T>(string name, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(ToolIcon),
            new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));
}
