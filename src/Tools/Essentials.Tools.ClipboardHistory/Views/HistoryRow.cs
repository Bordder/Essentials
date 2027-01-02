using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Essentials.Core;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>One row. The words are worked out when the row comes into view, so a long history opens at once.</summary>
internal sealed class HistoryRow(Entry entry, string[] words, int number, PictureCache pictures) : Observable
{
    private ImageSource? _thumb;
    private bool _asked;

    public Entry Entry { get; } = entry;
    public string[] Words { get; } = words;
    public string Number { get; } = number <= 9 ? number.ToString(CultureInfo.InvariantCulture) : "";
    public bool IsPinned => Entry.Pinned;
    public bool IsPicture => Entry.Kind == EntryKind.Picture;
    public bool HasGlyph => !IsPicture;
    public string Title => Describe.Title(Entry, Words);
    public string Detail => Describe.Detail(Entry, DateTime.UtcNow, CultureInfo.CurrentCulture);
    public string Spoken => $"{Title}, {Detail}{(IsPinned ? ", pinned" : "")}";

    public string Glyph => Entry.Kind switch
    {
        EntryKind.Link => "M10 14L14 10 M8.5 11.5L6 14A3.5 3.5 0 0 0 11 19L13.5 16.5 M15.5 12.5L18 10A3.5 3.5 0 0 0 13 5L10.5 7.5",
        EntryKind.Files => "M6 3H14L18 7V21H6Z M14 3V7H18",
        _ => "M5 7H19 M5 12H19 M5 17H13",
    };

    public ImageSource? Thumb
    {
        get
        {
            if (!_asked && IsPicture) Load();
            return _thumb;
        }
    }

    /// <summary>Works the age out again.</summary>
    public void Refresh() => Raise(nameof(Detail));

    private async void Load()
    {
        _asked = true;
        _thumb = await pictures.Thumb(Entry.Id);
        if (_thumb is not null) Raise(nameof(Thumb));
    }
}

/// <summary>Shows a row's title with the searched words in bold.</summary>
internal static class Marked
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.RegisterAttached(
        "Row", typeof(HistoryRow), typeof(Marked), new PropertyMetadata(null, OnChanged));

    public static HistoryRow? GetRow(DependencyObject target) => (HistoryRow?)target.GetValue(RowProperty);
    public static void SetRow(DependencyObject target, HistoryRow? row) => target.SetValue(RowProperty, row);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var block = (TextBlock)target;
        block.Inlines.Clear();
        if (e.NewValue is not HistoryRow row) return;
        var text = row.Title;
        var bold = new bool[text.Length];
        foreach (var word in row.Words)
            for (var at = 0; (at = text.IndexOf(word, at, StringComparison.OrdinalIgnoreCase)) >= 0; at += word.Length)
                Array.Fill(bold, true, at, word.Length);
        for (int start = 0, end; start < text.Length; start = end)
        {
            for (end = start + 1; end < text.Length && bold[end] == bold[start]; end++) { }
            var run = new Run(text[start..end]);
            if (bold[start]) run.FontWeight = FontWeights.Bold;
            block.Inlines.Add(run);
        }
    }
}
