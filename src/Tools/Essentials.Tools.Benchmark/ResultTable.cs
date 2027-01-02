using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Essentials.Telemetry;

namespace Essentials.Tools.Benchmark;

/// <summary>Results side by side, one column each.</summary>
internal sealed class ResultTable
{
    private readonly Grid _grid;
    private readonly int _columns;

    public ResultTable(Grid grid, int columns)
    {
        (_grid, _columns) = (grid, columns);
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
        for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
    }

    /// <param name="colour">The colour of each column in the chart.</param>
    public void Heads(IReadOnlyList<(string Title, string Subtitle)> heads, Func<int, Brush> colour)
    {
        NewRow();
        for (var i = 0; i < _columns; i++)
        {
            var head = new StackPanel();
            var key = new StackPanel { Orientation = Orientation.Horizontal };
            if (_columns > 1) key.Children.Add(new Rectangle { Width = 12, Height = 4, RadiusX = 2, RadiusY = 2, Fill = colour(i), Margin = new Thickness(0, 2, 7, 0) });
            key.Children.Add(Text(heads[i].Title, "BodyText", bold: true));
            head.Children.Add(key);
            head.Children.Add(Text(heads[i].Subtitle, "MutedText", 12));
            Place(head, i + 1);
        }
    }

    public void Add(ComparisonRow row)
    {
        NewRow();
        Place(Text(row.Name, "MutedText"), 0);
        for (var i = 0; i < _columns; i++)
        {
            var cell = new WrapPanel();
            cell.Children.Add(Text(row.Values[i]?.ToString(row.Format, CultureInfo.InvariantCulture) ?? "–", "BodyText", bold: true));
            if (row.Changes[i] is { } change)
            {
                // Words as well as a sign, because for some rows less is better.
                var meaning = row.Meaning(i) switch
                {
                    ChangeMeaning.Better => row.InDegrees ? "cooler" : "better",
                    ChangeMeaning.Worse => row.InDegrees ? "hotter" : "worse",
                    _ => "same",
                };
                var size = row.InDegrees ? change.ToString("+0;-0;0", CultureInfo.InvariantCulture) + "°" : change.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%";
                cell.Children.Add(Text($"  {size} {meaning}", "MutedText", 12.5));
            }
            Place(cell, i + 1);
        }
    }

    public void AddHardware(IReadOnlyList<KeyFigures> figures, string graphics = "Graphics", string processor = "Processor")
    {
        Hardware(graphics, h => Join((h.GpuLoad, "0'%'"), (h.GpuTemperature, "0 °C"), (h.GpuPower, "0 W")));
        Hardware(processor, h => Join((h.CpuLoad, "0'%'"), (h.CpuTemperature, "0 °C"), (h.CpuPower, "0 W")));

        void Hardware(string name, Func<KeyFigures, string> text)
        {
            if (figures.All(f => text(f).Length == 0)) return;
            NewRow();
            Place(Text(name, "MutedText"), 0);
            for (var i = 0; i < _columns; i++) Place(Text(text(figures[i]), "BodyText"), i + 1);
        }

        static string Join(params (double? Value, string Format)[] parts) =>
            string.Join(", ", parts.Where(p => p.Value is not null).Select(p => p.Value!.Value.ToString(p.Format, CultureInfo.InvariantCulture)));
    }

    private void NewRow()
    {
        if (_grid.RowDefinitions.Count > 0)
        {
            var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
            line.SetResourceReference(Border.BackgroundProperty, "LineBrush");
            Grid.SetColumnSpan(line, _columns + 1);
            Grid.SetRow(line, _grid.RowDefinitions.Count - 1);
            _grid.Children.Add(line);
        }
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
    }

    private void Place(FrameworkElement element, int column)
    {
        element.Margin = new Thickness(0, 5, 8, 6);
        Grid.SetColumn(element, column);
        Grid.SetRow(element, _grid.RowDefinitions.Count - 1);
        _grid.Children.Add(element);
    }

    private static TextBlock Text(string text, string style, double? size = null, bool bold = false)
    {
        var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        if (size is { } s) block.FontSize = s;
        if (bold) block.FontWeight = FontWeights.SemiBold;
        return block;
    }
}
