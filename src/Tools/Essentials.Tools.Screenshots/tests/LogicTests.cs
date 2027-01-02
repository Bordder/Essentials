namespace Essentials.Tools.Screenshots.Tests;

public class PixelRectTests
{
    [Fact]
    public void A_drag_in_any_direction_includes_both_end_pixels()
    {
        var expected = new PixelRect(-5, 2, 11, 9);
        Assert.Equal(expected, PixelRect.FromDrag(-5, 2, 5, 10));
        Assert.Equal(expected, PixelRect.FromDrag(5, 10, -5, 2));
        Assert.Equal(expected, PixelRect.FromDrag(5, 2, -5, 10));
    }

    [Fact]
    public void Intersect_of_separate_rectangles_is_empty() =>
        Assert.True(new PixelRect(0, 0, 10, 10).Intersect(new PixelRect(10, 0, 5, 5)).IsEmpty);

    [Fact]
    public void Move_inside_keeps_the_size()
    {
        var outer = new PixelRect(-100, 0, 200, 100);
        Assert.Equal(new PixelRect(-100, 70, 50, 30), new PixelRect(-400, 500, 50, 30).MoveInside(outer));
    }
}

public class WindowPickerTests
{
    private static readonly PixelRect Left = new(-1920, 0, 1920, 1080), Main = new(0, 0, 2560, 1440);
    private static readonly PixelRect Desktop = new(-1920, 0, 4480, 1440);

    [Fact]
    public void Front_window_wins_and_is_cut_to_the_desktop()
    {
        PixelRect[] windows = [new(2000, 100, 900, 500), new(1900, 0, 600, 600)];
        Assert.Equal(new PixelRect(2000, 100, 560, 500), WindowPicker.Pick(2100, 200, windows, [Left, Main], Desktop));
        Assert.Equal(windows[1], WindowPicker.Pick(1950, 50, windows, [Left, Main], Desktop));
    }

    [Fact]
    public void Empty_desktop_picks_the_screen_under_the_pointer() =>
        Assert.Equal(Left, WindowPicker.Pick(-1, 5, [], [Left, Main], Desktop));
}

public class MosaicTests
{
    [Fact]
    public void Averages_each_cell_including_partial_ones()
    {
        // 3 x 1 picture, cells of 2: the first cell averages two pixels, the last holds one.
        byte[] source = [0, 0, 0, 255, 100, 50, 10, 255, 7, 8, 9, 255];
        var (pixels, width, height) = Mosaic.Average(source, 3, new PixelRect(0, 0, 3, 1), 2);
        Assert.Equal((2, 1), (width, height));
        Assert.Equal(new byte[] { 50, 25, 5, 255, 7, 8, 9, 255 }, pixels);
    }

    [Fact]
    public void Reads_only_inside_the_area()
    {
        var source = new byte[4 * 4 * 4];
        Array.Fill(source, (byte)255);
        for (var y = 1; y < 3; y++)
        for (var x = 1; x < 3; x++)
            Array.Clear(source, (y * 4 + x) * 4, 4);
        var (pixels, _, _) = Mosaic.Average(source, 4, new PixelRect(1, 1, 2, 2), 8);
        Assert.Equal(new byte[4], pixels);
    }

    [Fact]
    public void Soften_leaves_a_flat_colour_alone()
    {
        var flat = Enumerable.Repeat((byte)200, 5 * 3 * 4).ToArray();
        Assert.Equal(flat, Mosaic.Soften(flat, 5, 3));
    }
}

public class HistoryTests
{
    [Fact]
    public void Undo_redo_and_a_new_step_drops_the_redo()
    {
        var history = new History<string>("a");
        Assert.False(history.Undo());
        history.Push("b");
        history.Push("c");
        Assert.True(history.Undo());
        Assert.Equal("b", history.Current);
        history.Push("d");
        Assert.False(history.CanRedo);
        Assert.True(history.Undo());
        Assert.Equal("b", history.Current);
    }

    [Fact]
    public void Repeated_named_steps_undo_together_until_ended()
    {
        var history = new History<string>("a");
        history.Push("b", "size");
        history.Push("c", "size");
        history.EndStep();
        history.Push("d", "size");
        history.Undo();
        Assert.Equal("c", history.Current);
        history.Undo();
        Assert.Equal("a", history.Current);
    }
}

public class FileNameTests
{
    [Fact]
    public void Adds_a_number_when_the_name_is_taken()
    {
        var time = new DateTime(2026, 12, 30, 21, 5, 9);
        var first = FileNames.Next("shots", time, ".png", _ => false);
        Assert.Equal("Screenshot 2026-12-30 210509.png", Path.GetFileName(first));
        var taken = new HashSet<string> { first, first.Replace(".png", " (2).png") };
        Assert.Equal("Screenshot 2026-12-30 210509 (3).png", Path.GetFileName(FileNames.Next("shots", time, ".png", taken.Contains)));
    }
}

public class ReadTextTests
{
    private static string Join(bool oneParagraph, params string[][] lines) => ReadText.Join(lines.Select(l => new[] { new TextLine(l, 0, 0, 0, 0) }), oneParagraph, "\n");

    [Fact]
    public void Keeps_lines_and_skips_empty_ones() =>
        Assert.Equal("Save as\nPNG file", Join(false, ["Save", "as"], [], ["PNG", "file"]));

    [Fact]
    public void One_paragraph_joins_lines_and_split_words() =>
        Assert.Equal("a well-known fact 5 - 3", Join(true, ["a", "well-"], ["known", "fact"], ["5", "-"], ["3"]));

    [Fact]
    public void Chinese_and_Japanese_get_no_spaces_but_Korean_and_mixed_text_do()
    {
        Assert.Equal("設定を開く", Join(false, ["設", "定", "を", "開", "く"]));
        Assert.Equal("你好世界", Join(true, ["你", "好"], ["世", "界"]));
        Assert.Equal("설정 열기", Join(false, ["설정", "열기"]));
        Assert.Equal("Windows 設定", Join(false, ["Windows", "設", "定"]));
    }

    [Fact]
    public void Preview_is_one_short_line()
    {
        Assert.Equal("one two", ReadText.Preview("one\r\n  two"));
        Assert.Equal(new string('x', 90) + "...", ReadText.Preview(new string('x', 200)));
    }
}

public class TextPictureTests
{
    [Fact]
    public void Doubles_the_picture_and_adds_a_margin_in_the_corner_colour()
    {
        byte[] source = [10, 20, 30, 255, 200, 200, 200, 255];
        var (pixels, width, height, _) = TextPicture.Prepare(source, 2, 1, 10000, 2);
        Assert.Equal((4 + 48, 2 + 48), (width, height));
        Assert.Equal(new byte[] { 10, 20, 30, 255 }, pixels[..4]);
        Assert.Equal(new byte[] { 10, 20, 30, 255 }, pixels[^4..]);
        var lastInside = (24 * width + 24 + 3) * 4;
        Assert.Equal(new byte[] { 200, 200, 200, 255 }, pixels[lastInside..(lastInside + 4)]);
    }

    [Fact]
    public void A_whole_4K_screen_stays_a_sensible_size()
    {
        var ready = TextPicture.Prepare(new byte[3840 * 2160 * 4], 3840, 2160, 10000, 3);
        Assert.InRange((long)ready.Width * ready.Height, 31_000_000, 33_000_000);
    }

    [Theory]
    [InlineData(5120, 20)]
    [InlineData(20, 5120)]
    public void Never_goes_over_the_reader_s_limit(int width, int height)
    {
        var ready = TextPicture.Prepare(new byte[width * height * 4], width, height, 2600, 3);
        Assert.True(Math.Max(ready.Width, ready.Height) <= 2600);
        // See-through turns white.
        Assert.Equal(255, ready.Pixels[0]);
    }
}

public class TextRowsTests
{
    private static TextLine At(double x, double y, string text, double height = 20) => new(text.Split(' '), x, y, text.Length * 9, height);
    private static string Read(params TextLine[] lines) => ReadText.Join(TextRows.Arrange(lines), false, "\n");

    [Fact]
    public void A_table_read_by_column_comes_back_in_rows() => Assert.Equal(
        "Name\tSize\nreport.pdf\t120 KB\nholiday.png\t3 MB",
        Read(At(0, 0, "Name"), At(0, 30, "report.pdf"), At(0, 60, "holiday.png"), At(300, 2, "Size"), At(300, 31, "120 KB"), At(300, 59, "3 MB")));

    [Fact]
    public void Columns_of_sentences_stay_apart() => Assert.Equal(
        "the first column has a\nsentence that goes on\nwhile the second one is\nabout something else",
        Read(At(0, 0, "the first column has a"), At(0, 30, "sentence that goes on"), At(400, 0, "while the second one is"), At(400, 30, "about something else")));

    [Fact]
    public void A_list_with_one_stray_label_keeps_the_order_it_was_read_in() => Assert.Equal(
        "One\nTwo\nThree\nNew",
        Read(At(0, 0, "One"), At(0, 30, "Two"), At(0, 60, "Three"), At(300, 0, "New")));

    [Fact]
    public void A_second_look_adds_only_what_was_skipped_and_in_its_place()
    {
        TextLine[] first = [At(0, 0, "Name"), At(0, 60, "holiday.png"), At(300, 0, "Size")];
        TextLine[] second = [At(1, 1, "Nane"), At(0, 30, "report.pdf"), At(300, 31, "120 KB"), At(300, 59, "3 MB")];
        Assert.Equal(["Name", "report.pdf", "holiday.png", "Size", "120 KB", "3 MB"],
            TextRows.AddSkipped(first, second).Select(l => string.Join(' ', l.Words)));
    }

    [Fact]
    public void Nothing_read_gives_nothing() => Assert.Equal("", Read());
}
