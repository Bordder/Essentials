using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Essentials.Tools.FileSearch;

/// <summary>Shows a file name with the searched words in bold: hl:HighlightedName.Row="{Binding}" on a TextBlock.</summary>
public static class HighlightedName
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.RegisterAttached(
        "Row", typeof(ResultRow), typeof(HighlightedName), new PropertyMetadata(null, OnChanged));

    public static ResultRow? GetRow(DependencyObject text) => (ResultRow?)text.GetValue(RowProperty);
    public static void SetRow(DependencyObject text, ResultRow? row) => text.SetValue(RowProperty, row);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var text = (TextBlock)target;
        text.Inlines.Clear();
        if (e.NewValue is not ResultRow row) return;
        var at = 0;
        foreach (var (start, length) in row.Highlights)
        {
            if (start > at) text.Inlines.Add(new Run(row.Name[at..start]));
            text.Inlines.Add(new Run(row.Name.Substring(start, length)) { FontWeight = FontWeights.Bold });
            at = start + length;
        }
        if (at < row.Name.Length) text.Inlines.Add(new Run(row.Name[at..]));
    }
}
