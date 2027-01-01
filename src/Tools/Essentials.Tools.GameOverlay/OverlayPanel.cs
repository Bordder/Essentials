using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Essentials.Telemetry;

namespace Essentials.Tools.GameOverlay;

/// <summary>Draws the overlay. The game and the preview use the same one, so the preview never lies.</summary>
public sealed class OverlayPanel : FrameworkElement
{
    private const double Pad = 10, Gap = 12, LineGap = 3, GraphWidth = 170, GraphHeight = 38;
    private static readonly Typeface Face = new(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush TextColour = Frozen(Color.FromRgb(0xF1, 0xF3, 0xF4)), WarnColour = Frozen(Color.FromRgb(0xFF, 0x9A, 0x8A)),
        Edge = Frozen(Color.FromArgb(0xC0, 0, 0, 0));

    private OverlaySettings _settings = new();
    private IReadOnlyList<OverlayLine> _lines = [];
    private IReadOnlyList<double> _graph = [];

    private readonly record struct Piece(FormattedText Text, FormattedText Shadow, Point At);

    private readonly List<Piece> _pieces = [];
    private Rect? _graphArea;

    public void Show(OverlaySettings settings, IReadOnlyList<OverlayLine> lines, IReadOnlyList<double> recent)
    {
        (_settings, _lines, _graph) = (settings, lines, recent);
        InvalidateMeasure();
        InvalidateVisual();
    }

    private double Unit => _settings.Size / 100;

    protected override Size MeasureOverride(Size available)
    {
        _pieces.Clear();
        _graphArea = null;
        var labelBrush = LabelBrush();
        var graph = _settings.Items.Contains(OverlayItem.Graph);
        if (_lines.Count == 0 && !graph) return default;

        var size = _settings.Shape == OverlayShape.List ? List() : Bar();
        return new Size(Math.Ceiling(size.Width), Math.Ceiling(size.Height));

        Size List()
        {
            var names = _settings.ShowLabels ? _lines.Select(l => Text(l.Label, labelBrush, 13).Width).DefaultIfEmpty(0).Max() + Gap * Unit : 0;
            double y = Pad * Unit, right = 0;
            foreach (var line in _lines)
            {
                var big = line.Label == "FPS";
                var x = Pad * Unit + names;
                var height = Text("0", TextColour, big ? 24 : 14).Height;
                if (_settings.ShowLabels) Put(line.Label, labelBrush, 13, Pad * Unit, y, height);
                for (var i = 0; i < line.Values.Count; i++)
                {
                    var value = line.Values[i];
                    var width = Put(value.Text, value.Warn ? WarnColour : TextColour, big ? 24 : 14, x, y, height);
                    // Room for the longest number, so the overlay does not twitch.
                    x += Math.Max(width, line.Values.Count > 1 ? Text(Widest(value.Text), TextColour, 14).Width : 0) + Gap * Unit;
                }
                right = Math.Max(right, x - Gap * Unit);
                y += height + LineGap * Unit;
            }
            if (graph)
            {
                _graphArea = new Rect(Pad * Unit, y + 2 * Unit, Math.Max(GraphWidth * Unit, right - Pad * Unit), GraphHeight * Unit);
                right = _graphArea.Value.Right;
                y = _graphArea.Value.Bottom + LineGap * Unit;
            }
            return new Size(right + Pad * Unit, y + (Pad - LineGap) * Unit);
        }

        Size Bar()
        {
            var x = Pad * Unit;
            var y = Pad * 0.6 * Unit;
            var height = Text("0", TextColour, 14).Height;
            foreach (var line in _lines)
            {
                if (_settings.ShowLabels) x += Put(line.Label, labelBrush, 13, x, y, height) + 6 * Unit;
                foreach (var value in line.Values)
                {
                    var width = Put(value.Text, value.Warn ? WarnColour : TextColour, 14, x, y, height);
                    x += Math.Max(width, Text(Widest(value.Text), TextColour, 14).Width) + 7 * Unit;
                }
                x += Gap * Unit;
            }
            if (graph)
            {
                _graphArea = new Rect(x, y, GraphWidth * 0.7 * Unit, height);
                x = _graphArea.Value.Right + Gap * Unit;
            }
            return new Size(x - Gap * Unit + Pad * Unit, y * 2 + height);
        }

        double Put(string text, Brush brush, double size, double x, double y, double lineHeight)
        {
            var formatted = Text(text, brush, size);
            _pieces.Add(new(formatted, Text(text, Edge, size), new Point(x, y + (lineHeight - formatted.Height) / 2)));
            return formatted.Width;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_pieces.Count == 0 && _graphArea is null) return;
        var back = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(_settings.Background, 0, 100) * 2.55), 0x0E, 0x10, 0x12));
        dc.DrawRoundedRectangle(back, null, new Rect(RenderSize), 7 * Unit, 7 * Unit);
        foreach (var piece in _pieces)
        {
            // A dark copy underneath keeps the text readable over a bright game without a background.
            dc.DrawText(piece.Shadow, piece.At + new Vector(Unit, Unit));
            dc.DrawText(piece.Text, piece.At);
        }
        if (_graphArea is { } area) DrawGraph(dc, area);
    }

    /// <summary>Frame times of the last seconds. A spike goes up and means a stutter.</summary>
    private void DrawGraph(DrawingContext dc, Rect area)
    {
        dc.DrawRectangle(Frozen(Color.FromArgb(0x50, 0, 0, 0)), null, area);
        if (_graph.Count < 2) return;
        var sorted = _graph.ToArray();
        Array.Sort(sorted);
        var top = Math.Max(sorted[sorted.Length / 2] * 3, 10);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            // One point per pixel column with its slowest frame, so no stutter goes missing.
            var columns = Math.Max(2, Math.Min((int)area.Width, _graph.Count));
            for (var c = 0; c < columns; c++)
            {
                double worst = 0;
                for (var i = _graph.Count * c / columns; i < _graph.Count * (c + 1) / columns; i++) worst = Math.Max(worst, _graph[i]);
                var point = new Point(area.Left + area.Width * c / (columns - 1), area.Bottom - 1 - Math.Min(worst / top, 1) * (area.Height - 2));
                if (c == 0) context.BeginFigure(point, false, false);
                else context.LineTo(point, true, true);
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(TextColour, 1.5 * Unit) { LineJoin = PenLineJoin.Round }, geometry);
    }

    private static string Widest(string text)
    {
        var digits = new string([.. text.Select(c => char.IsAsciiDigit(c) ? '0' : c)]);
        return digits.EndsWith('%') && digits.Length < 4 ? "000%" : digits.EndsWith(" W") && digits.Length < 5 ? "000 W" : digits;
    }

    private Brush LabelBrush()
    {
        try { return Frozen((Color)ColorConverter.ConvertFromString(_settings.LabelColour)); }
        catch (FormatException) { return TextColour; }
    }

    private FormattedText Text(string text, Brush brush, double size) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        Face, size * Unit, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static SolidColorBrush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
}
