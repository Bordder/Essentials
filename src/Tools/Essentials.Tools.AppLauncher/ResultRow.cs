using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Essentials.Core;

namespace Essentials.Tools.AppLauncher;

/// <summary>One row in the launcher window.</summary>
internal sealed class ResultRow(SearchResult result, int number, bool isPinned) : Observable
{
    private ImageSource? _icon;
    private string _detail = (isPinned ? "Pinned · " : "") + result.Item.Detail;

    public SearchResult Result { get; } = result;
    public LaunchItem Item => Result.Item;
    public string Name => Item.Name;
    public string Number { get; } = number.ToString();
    public string Glyph { get; } = Glyphs.For(result.Item.Kind);

    public ImageSource? Icon
    {
        get => _icon;
        set { _icon = value; Raise(); Raise(nameof(HasNoIcon)); }
    }

    public bool HasNoIcon => _icon is null;

    public string Detail
    {
        get => _detail;
        set { _detail = value; Raise(); }
    }

    // Screen readers read this for the row.
    public override string ToString() => $"{Name}, {Detail}";
}

/// <summary>Line drawings on a 24 by 24 grid, in the style of the app's own menu.</summary>
internal static class Glyphs
{
    public static string For(ItemKind kind) => kind switch
    {
        ItemKind.Setting => "M4 7H13 M19 7H20 M16 4.5A2.5 2.5 0 1 1 16 9.5A2.5 2.5 0 1 1 16 4.5Z M4 17H5 M11 17H20 M8 14.5A2.5 2.5 0 1 1 8 19.5A2.5 2.5 0 1 1 8 14.5Z",
        ItemKind.Command => "M12 3V11 M7 6.5A7.5 7.5 0 1 0 17 6.5",
        ItemKind.Web => "M12 3A9 9 0 1 1 12 21A9 9 0 1 1 12 3Z M3 12H21 M12 3C7 8 7 16 12 21C17 16 17 8 12 3",
        ItemKind.Answer => "M5 3H19V21H5Z M8 7H16 M8 12H9 M12 12H12.5 M15.5 12H16 M8 16.5H9 M12 16.5H12.5 M15.5 16.5H16",
        ItemKind.File => "M3 5H9L11 7.5H21V19H3Z",
        ItemKind.Game => "M7 7H17A5 5 0 0 1 17 17C15 17 14.5 15 13 15H11C9.5 15 9 17 7 17A5 5 0 0 1 7 7Z M8 10V13 M6.5 11.5H9.5 M16 11.5H16.5",
        _ => "M4 5H20V19H4Z M4 9H20",
    };
}

/// <summary>Shows a name with the matched letters in bold.</summary>
internal static class Highlight
{
    public static readonly DependencyProperty ResultProperty = DependencyProperty.RegisterAttached(
        "Result", typeof(SearchResult), typeof(Highlight), new PropertyMetadata(null, OnChanged));

    public static SearchResult? GetResult(DependencyObject o) => (SearchResult?)o.GetValue(ResultProperty);
    public static void SetResult(DependencyObject o, SearchResult? value) => o.SetValue(ResultProperty, value);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var text = (TextBlock)target;
        text.Inlines.Clear();
        if (e.NewValue is not SearchResult { Item.Name: var name } result) return;
        var bold = result.Positions.ToHashSet();
        for (var start = 0; start < name.Length;)
        {
            var end = start + 1;
            while (end < name.Length && bold.Contains(end) == bold.Contains(start)) end++;
            var run = new Run(name[start..end]);
            if (bold.Contains(start)) run.FontWeight = FontWeights.Bold;
            text.Inlines.Add(run);
            start = end;
        }
    }
}
