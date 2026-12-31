using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Essentials.Telemetry.Windows;

/// <param name="X">Must rise.</param>
public sealed record ChartSeries(string Name, double[] X, double[] Y);

/// <summary>A line chart for up to three series, with a crosshair that reads the values out.</summary>
public sealed class LineChart : FrameworkElement
{
    public const int MostSeries = 3;

    private const double TextSize = 12, Bottom = 22, Top = 8, Right = 12;

    // Checked for colour blindness and contrast on the app's own panel colours.
    private static readonly Color[] OnDark = [Rgb(0x338CED), Rgb(0xE76624), Rgb(0x00A888)];
    private static readonly Color[] OnLight = [Rgb(0x257DE0), Rgb(0xF47230), Rgb(0x00B894)];

    private IReadOnlyList<ChartSeries> _series = [];
    private Point? _mouse;

    public LineChart()
    {
        ClipToBounds = true;
        MouseMove += (_, e) => { _mouse = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _mouse = null; InvalidateVisual(); };
    }

    public Func<double, string> FormatY { get; set; } = v => v.ToString("0.#", CultureInfo.InvariantCulture);
    public Func<double, string> FormatX { get; set; } = v => v.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>Always show at least this range, so a steady line does not look dramatic.</summary>
    public double LeastRange { get; set; } = 1;
    public bool FromZero { get; set; }

    /// <summary>The top of the scale when a few values far above the rest would flatten everything else.</summary>
    public double? CapY { get; set; }
    public string EmptyText { get; set; } = "";

    public IReadOnlyList<ChartSeries> Series
    {
        get => _series;
        set { _series = [.. value.Where(s => s.X.Length > 0).Take(MostSeries)]; InvalidateVisual(); }
    }

    /// <summary>The colour of a series on the current theme, for legends.</summary>
    public Brush SeriesBrush(int index)
    {
        var dark = Resource("PanelBrush") is SolidColorBrush { Color: var c } && c.R + c.G + c.B < 384;
        var brush = new SolidColorBrush((dark ? OnDark : OnLight)[index]);
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so the mouse is seen everywhere
        if (_series.Count == 0)
        {
            var empty = Text(EmptyText);
            empty.MaxTextWidth = Math.Max(1, ActualWidth);
            dc.DrawText(empty, new Point(0, Math.Max(0, (ActualHeight - empty.Height) / 2)));
            return;
        }

        var (low, high) = Range();
        var step = NiceStep((high - low) / 4);
        low = Math.Floor(low / step) * step;
        high = Math.Ceiling(high / step) * step;
        var labels = new List<(double Value, FormattedText Text)>();
        for (var v = low; v <= high + step / 2; v += step) labels.Add((v, Text(FormatY(v))));

        var plot = new Rect(new Point(Math.Ceiling(labels.Max(l => l.Text.Width)) + 10, Top),
            new Point(Math.Max(ActualWidth - Right, 80), Math.Max(ActualHeight - Bottom, Top + 20)));
        var minX = _series.Min(s => s.X[0]);
        var maxX = Math.Max(_series.Max(s => s.X[^1]), minX + 0.001);
        double X(double v) => plot.Left + (v - minX) / (maxX - minX) * plot.Width;
        double Y(double v) => plot.Bottom - (Math.Clamp(v, low, high) - low) / (high - low) * plot.Height;

        var grid = new Pen(Resource("LineBrush"), 1);
        foreach (var (value, text) in labels)
        {
            var y = Math.Round(Y(value)) + 0.5;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            dc.DrawText(text, new Point(plot.Left - 8 - text.Width, y - text.Height / 2));
        }
        var xStep = NiceStep((maxX - minX) / 5);
        for (var v = Math.Ceiling(minX / xStep) * xStep; v <= maxX; v += xStep)
        {
            var text = Text(FormatX(v));
            dc.DrawText(text, new Point(Math.Clamp(X(v) - text.Width / 2, plot.Left, plot.Right - text.Width), plot.Bottom + 5));
        }

        dc.PushClip(new RectangleGeometry(Rect.Inflate(plot, 0, 2)));
        for (var i = 0; i < _series.Count; i++)
        {
            var pen = new Pen(SeriesBrush(i), _series[i].X.Length > plot.Width * 2 ? 1 : 2) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, pen, Line(_series[i], X, Y, plot.Left));
        }
        dc.Pop();
        if (_mouse is { } mouse && mouse.X >= plot.Left && mouse.X <= plot.Right)
            Crosshair(dc, plot, minX + (mouse.X - plot.Left) / plot.Width * (maxX - minX), X, Y);
    }

    /// <summary>Draws the lowest and highest value of each pixel column, so no spike is lost and long runs stay fast.</summary>
    private static StreamGeometry Line(ChartSeries series, Func<double, double> x, Func<double, double> y, double left)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var started = false;
            for (var i = 0; i < series.X.Length;)
            {
                var column = Math.Floor(x(series.X[i]) - left);
                var (first, min, max) = (i, series.Y[i], series.Y[i]);
                for (; i < series.X.Length && Math.Floor(x(series.X[i]) - left) <= column; i++)
                {
                    min = Math.Min(min, series.Y[i]);
                    max = Math.Max(max, series.Y[i]);
                }
                Go(new Point(x(series.X[first]), y(series.Y[first])));
                if (i - first < 2) continue;
                Go(new Point(x(series.X[first]), y(max)));
                Go(new Point(x(series.X[first]), y(min)));
                Go(new Point(x(series.X[i - 1]), y(series.Y[i - 1])));
            }

            void Go(Point point)
            {
                if (started) context.LineTo(point, true, true);
                else context.BeginFigure(point, false, false);
                started = true;
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private void Crosshair(DrawingContext dc, Rect plot, double at, Func<double, double> x, Func<double, double> y)
    {
        var lines = new List<(int Series, FormattedText Text, double X, double Y)>();
        for (var i = 0; i < _series.Count; i++)
        {
            var series = _series[i];
            var index = Array.BinarySearch(series.X, at);
            if (index < 0) index = ~index;
            if (index >= series.X.Length) { if (at > series.X[^1] + (series.X[^1] - series.X[0]) * 0.02) continue; index = series.X.Length - 1; }
            if (index > 0 && at - series.X[index - 1] < series.X[index] - at) index--;
            var name = _series.Count > 1 ? $"{series.Name}: " : "";
            lines.Add((i, Text($"{name}{FormatY(series.Y[index])}", "TextBrush"), series.X[index], series.Y[index]));
        }
        if (lines.Count == 0) return;

        var lineX = Math.Round(x(lines[0].X)) + 0.5;
        dc.DrawLine(new Pen(Resource("MutedBrush"), 1), new Point(lineX, plot.Top), new Point(lineX, plot.Bottom));
        var ring = new Pen(Resource("PanelBrush"), 2);
        foreach (var line in lines) dc.DrawEllipse(SeriesBrush(line.Series), ring, new Point(x(line.X), y(line.Y)), 5, 5);

        var head = Text(FormatX(lines[0].X));
        const double Pad = 10, Key = 14;
        var width = Math.Max(head.Width, lines.Max(l => l.Text.Width) + Key) + Pad * 2;
        var height = head.Height + lines.Sum(l => l.Text.Height + 2) + Pad * 1.6;
        var left = lineX + 12 + width > ActualWidth ? lineX - 12 - width : lineX + 12;
        var box = new Rect(Math.Max(0, left), plot.Top, width, height);
        dc.DrawRoundedRectangle(Resource("RaisedBrush"), new Pen(Resource("LineBrush"), 1), box, 6, 6);
        var textY = box.Top + Pad * 0.8;
        dc.DrawText(head, new Point(box.Left + Pad, textY));
        textY += head.Height + 2;
        foreach (var line in lines)
        {
            dc.DrawRoundedRectangle(SeriesBrush(line.Series), null, new Rect(box.Left + Pad, textY + line.Text.Height / 2 - 1.5, 9, 3), 1.5, 1.5);
            dc.DrawText(line.Text, new Point(box.Left + Pad + Key, textY));
            textY += line.Text.Height + 2;
        }
    }

    private (double Low, double High) Range()
    {
        var low = FromZero ? 0 : _series.Min(s => s.Y.Min());
        var high = _series.Max(s => s.Y.Max());
        if (CapY is { } cap) high = Math.Min(high, cap);
        if (high - low < LeastRange)
        {
            var middle = (high + low) / 2;
            (low, high) = FromZero ? (0, LeastRange) : (Math.Max(low < 0 ? low : 0, middle - LeastRange / 2), middle + LeastRange / 2);
        }
        return (low, high);
    }

    private static double NiceStep(double rough)
    {
        var size = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(rough, 1e-9))));
        return (rough / size) switch { <= 1 => 1, <= 2 => 2, <= 5 => 5, _ => 10 } * size;
    }

    private Brush Resource(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

    private FormattedText Text(string text, string brush = "MutedBrush") => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(TryFindResource("BodyFont") as FontFamily ?? SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        TextSize, Resource(brush), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
}
