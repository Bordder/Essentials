using Essentials.FileIndex;

namespace Essentials.FileIndex.Tests;

public class SearchTests
{
    private static readonly char S = Path.DirectorySeparatorChar;
    private static readonly DateTime Now = new(2026, 12, 30, 15, 0, 0, DateTimeKind.Local);
    private const long Mb = 1024 * 1024;

    private static uint At(int year, int month, int day) => FileTimes.ToSeconds(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Local));

    private static VolumeIndex Sample()
    {
        var index = new VolumeIndex($"C:{S}");
        var holiday = index.Add(0, "Holiday 2025", 0, At(2025, 8, 1), EntryFlags.Folder);
        index.Add(holiday, "beach.jpg", 4 * Mb, At(2025, 8, 2), EntryFlags.None);
        index.Add(holiday, "beach sunset.png", 9 * Mb, At(2025, 8, 3), EntryFlags.None);
        var work = index.Add(0, "Work", 0, At(2026, 12, 30), EntryFlags.Folder);
        index.Add(work, "report.docx", 20_000, At(2026, 12, 30), EntryFlags.None);
        index.Add(work, "annual report.pdf", 2 * Mb, At(2026, 12, 29), EntryFlags.None);
        index.Add(work, "notes.txt", 100, At(2024, 1, 5), EntryFlags.None);
        index.Add(work, "secret.txt", 100, At(2024, 1, 5), EntryFlags.Hidden);
        index.Add(0, "report", 0, At(2023, 1, 1), EntryFlags.Folder);
        var windows = index.Add(0, "Windows", 0, 0, EntryFlags.Folder);
        index.Add(windows, "report.exe", 5, At(2026, 12, 30), EntryFlags.None);
        return index;
    }

    private static string[] Names(string text, SearchOptions? options = null) =>
        [.. FileSearch.Run([Sample()], Query.Parse(text, Now), options ?? new SearchOptions(), default).Items.Select(i => i.Name)];

    private static void Same(string[] expected, string[] actual) => Assert.Equal(expected.Order(), actual.Order());

    [Fact]
    public void Matches_part_of_a_name_in_any_case() => Same(["beach.jpg", "beach sunset.png"], Names("BEA"));

    [Fact]
    public void All_words_must_match_in_any_order() => Same(["annual report.pdf"], Names("report annual"));

    [Fact]
    public void A_word_may_match_the_folder_instead() => Same(["beach.jpg", "beach sunset.png"], Names("holiday beach"));

    [Fact]
    public void A_letter_does_not_match_the_drive() => Assert.Empty(Names("notes c"));

    [Fact]
    public void One_word_does_not_list_everything_inside_a_matching_folder() => Same(["Holiday 2025"], Names("holiday"));

    [Fact]
    public void Quotes_keep_words_together() => Same(["annual report.pdf"], Names("\"annual report\""));

    [Theory]
    [InlineData("report -annual -exe", new[] { "report", "report.docx" })]
    [InlineData("report !annual !exe", new[] { "report", "report.docx" })]
    [InlineData("notes|beach.jpg", new[] { "notes.txt", "beach.jpg" })]
    [InlineData("*.txt", new[] { "notes.txt", "secret.txt" })]
    [InlineData("b???h.*", new[] { "beach.jpg" })]
    [InlineData("ext:pdf;docx", new[] { "annual report.pdf", "report.docx" })]
    [InlineData("ext:.PNG", new[] { "beach sunset.png" })]
    [InlineData("size:>3mb file:", new[] { "beach.jpg", "beach sunset.png" })]
    [InlineData("size:1mb..5mb file:", new[] { "beach.jpg", "annual report.pdf" })]
    [InlineData("size:<1kb file: report", new[] { "report.exe" })]
    [InlineData("folder: report", new[] { "report" })]
    [InlineData("date:today file:", new[] { "report.docx", "report.exe" })]
    [InlineData("date:yesterday", new[] { "annual report.pdf" })]
    [InlineData("date:2025 file:", new[] { "beach.jpg", "beach sunset.png" })]
    [InlineData("date:2025-08-02", new[] { "beach.jpg" })]
    [InlineData("date:<2024-02 file:", new[] { "notes.txt", "secret.txt" })]
    [InlineData("date:>2025-08-02 beach", new[] { "beach sunset.png" })]
    [InlineData("work\\", new[] { "report.docx", "annual report.pdf", "notes.txt", "secret.txt" })]
    [InlineData("c:\\work\\not", new[] { "notes.txt" })]
    [InlineData("c:/work/*.pdf", new[] { "annual report.pdf" })]
    [InlineData("-", new[] { "" })]
    public void Understands_the_search_language(string text, string[] expected)
    {
        if (expected is [""]) Assert.Equal(11, Names(text).Length);
        else Same(expected, Names(text));
    }

    [Fact]
    public void Best_match_puts_exact_names_first_and_system_folders_last()
    {
        Assert.Equal(["report", "report.docx", "report.exe", "annual report.pdf"], Names("report"));
    }

    [Theory]
    [InlineData(SortBy.Name, false, "annual report.pdf")]
    [InlineData(SortBy.Name, true, "report.exe")]
    [InlineData(SortBy.Size, true, "annual report.pdf")]
    [InlineData(SortBy.Size, false, "report")]
    [InlineData(SortBy.Modified, false, "report")]
    [InlineData(SortBy.Folder, true, "annual report.pdf")]
    public void Sorts(SortBy sort, bool descending, string first) =>
        Assert.Equal(first, Names("report", new SearchOptions { Sort = sort, Descending = descending })[0]);

    [Fact]
    public void Natural_order_is_used_for_numbers()
    {
        var index = new VolumeIndex($"C:{S}");
        foreach (var n in new[] { 10, 9, 1, 100, 2 }) index.Add(0, $"img{n}.png", 1, 0, EntryFlags.None);
        var result = FileSearch.Run([index], Query.Parse("img", Now), new SearchOptions { Sort = SortBy.Name }, default);
        Assert.Equal(["img1.png", "img2.png", "img9.png", "img10.png", "img100.png"], result.Items.Select(i => i.Name));
    }

    [Fact]
    public void Filters_by_type_and_can_leave_out_hidden_files()
    {
        Same(["beach.jpg", "beach sunset.png"], Names("", new SearchOptions { Type = FileTypes.Pictures }));
        Same(["Holiday 2025", "Work", "report", "Windows"], Names("", new SearchOptions { Type = FileTypes.Folders }));
        Same(["notes.txt"], Names("*.txt", new SearchOptions { IncludeHidden = false }));
    }

    [Fact]
    public void Keeps_the_best_and_still_counts_the_rest()
    {
        var index = new VolumeIndex($"C:{S}");
        for (var i = 0; i < 50_000; i++) index.Add(0, $"file{i}", i, 0, EntryFlags.None);
        var result = FileSearch.Run([index], Query.Parse("file", Now), new SearchOptions { Sort = SortBy.Size, Descending = true, Limit = 100 }, default);
        Assert.Equal(50_000, result.Total);
        Assert.Equal(Enumerable.Range(0, 100).Select(i => 49_999L - i), result.Items.Select(i => i.Size));
    }

    [Fact]
    public void Merges_drives_in_order()
    {
        var c = new VolumeIndex($"C:{S}");
        var d = new VolumeIndex($"D:{S}");
        c.Add(0, "b.txt", 1, 0, EntryFlags.None);
        d.Add(0, "a.txt", 1, 0, EntryFlags.None);
        var result = FileSearch.Run([c, d], Query.Parse("txt", Now), new SearchOptions { Sort = SortBy.Name }, default);
        Assert.Equal([$"D:{S}a.txt", $"C:{S}b.txt"], result.Items.Select(i => i.Path));
    }

    [Fact]
    public void Says_which_filter_it_did_not_understand()
    {
        Assert.Contains("banana", Query.Parse("size:banana report", Now).Problem);
        Assert.Null(Query.Parse("size: report", Now).Problem);
        Assert.Equal(4, Names("size:banana report").Length);
    }

    [Fact]
    public void Shows_where_the_words_are_in_the_name() =>
        Assert.Equal([new Highlight(0, 6), new Highlight(7, 4)], Query.Parse("rep annual repo -pdf", Now).Highlights("annual report.pdf"));

    [Fact]
    public void Stops_when_cancelled()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FileSearch.Run([Sample()], Query.Parse("a", Now), new SearchOptions(), stop.Token));
    }
}
