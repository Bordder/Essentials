using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Essentials.Tools.ClipboardHistory;

namespace ClipboardHistory.Tests;

public class HistoryTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    private static Entry Text(string text, string app = "notepad", int minutesAgo = 0, byte[]? html = null) =>
        Entry.FromText(text, html, null, app, Now.AddMinutes(-minutesAgo));

    private static History With(params Entry[] entries) => new(entries);

    [Fact]
    public void Newest_is_first()
    {
        var history = With();
        history.Add(Text("one"), false);
        history.Add(Text("two"), false);
        Assert.Equal(["two", "one"], history.Entries.Select(e => e.Text));
    }

    [Fact]
    public void Copying_the_same_again_moves_it_up_and_keeps_pin_id_and_formatting()
    {
        var first = Text("one", "chrome", 10, [1]) with { Pinned = true };
        var history = With(first, Text("two", minutesAgo: 5));
        history.Add(Text("one", "Essentials"), fromEssentials: true);
        var top = history.Entries[0];
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal((first.Id, true, "chrome", Now), (top.Id, top.Pinned, top.App, top.CopiedAt));
        Assert.Equal([1], top.Html!);
    }

    [Fact]
    public void Text_and_files_with_the_same_words_are_different()
    {
        var history = With(Text("a.txt"));
        history.Add(Entry.FromFiles(["a.txt"], "explorer", Now), false);
        Assert.Equal(2, history.Entries.Count);
    }

    [Theory]
    [InlineData("chrome", 1, false, true)]   // what a password add-on does
    [InlineData("chrome", 6, false, false)]  // too late to be that
    [InlineData("chrome", 1, true, false)]   // pinned on purpose
    [InlineData("excel", 1, false, false)]   // Excel wipes the clipboard all the time
    public void A_browser_copy_that_is_wiped_soon_is_forgotten(string app, int minutes, bool pin, bool forgotten)
    {
        var history = With(Text("older"));
        var secret = history.Add(Text("hunter2", app), false);
        history.SetPinned(secret.Id, pin);
        Assert.Equal(forgotten, history.ForgetWiped(Now.AddMinutes(minutes)) is not null);
        Assert.Equal(!forgotten, history.Entries.Any(e => e.Text == "hunter2"));
    }

    [Fact]
    public void A_wipe_after_something_private_leaves_the_last_entry_alone()
    {
        var history = With();
        history.Add(Text("keep me", "chrome"), false);
        history.ClipboardMovedOn();
        Assert.Null(history.ForgetWiped(Now));
        Assert.Single(history.Entries);
    }

    [Fact]
    public void Old_entries_go_and_pinned_ones_stay()
    {
        var old = 31 * 24 * 60;
        var history = With(Text("new"), Text("old", minutesAgo: old), Text("pinned", minutesAgo: old) with { Pinned = true });
        Assert.Equal(["old"], history.Trim(Now, 30).Select(e => e.Text));
        Assert.Empty(history.Trim(Now.AddYears(3), 0));
        Assert.Equal(["new", "pinned"], history.Entries.Select(e => e.Text));
    }

    [Fact]
    public void Too_many_entries_lose_the_oldest()
    {
        var history = With(Enumerable.Range(0, History.MaxEntries + 5).Select(i => Text($"n{i}", minutesAgo: i)).ToArray());
        Assert.Equal(5, history.Trim(Now, 0).Count);
        Assert.Equal("n0", history.Entries[0].Text);
        Assert.Equal($"n{History.MaxEntries - 1}", history.Entries[^1].Text);
    }

    [Fact]
    public void Too_many_picture_bytes_lose_the_oldest_picture_only()
    {
        Entry Picture(int i) => Entry.FromPicture([(byte)i], 10, 10, "x", Now.AddMinutes(-i)) with { PictureBytes = 200_000_000 };
        var history = With(Picture(1), Text("words", minutesAgo: 3), Picture(2));
        Assert.Single(history.Trim(Now, 0));
        Assert.Equal([EntryKind.Picture, EntryKind.Text], history.Entries.Select(e => e.Kind));
    }

    [Fact]
    public void Clear_keeps_pinned()
    {
        var history = With(Text("a"), Text("b") with { Pinned = true });
        history.Clear();
        Assert.Equal(["b"], history.Entries.Select(e => e.Text));
    }

    [Theory]
    [InlineData("MILK eggs", "shopping: eggs and milk")]
    [InlineData("edge", "https://example.com/page")]
    [InlineData("report", "")]
    [InlineData("  ", "shopping: eggs and milk|https://example.com/page||")]
    [InlineData("nothing like it", null)]
    [InlineData("screens", "")]
    public void Search_finds_every_word_anywhere(string query, string? expected)
    {
        var history = With(Text("shopping: eggs and milk"), Text("https://example.com/page", "msedge", 1),
            Entry.FromFiles([@"C:\Work\Report.pdf"], "explorer", Now.AddMinutes(-2)),
            Entry.FromPicture([1], 5, 5, "", Now.AddMinutes(-3)));
        Assert.Equal(expected?.Split('|') ?? [], history.Search(query).Select(e => e.Text));
    }

    [Fact]
    public void Filters_by_kind()
    {
        var history = With(Text("words"), Text("https://a.b"), Entry.FromPicture([1], 5, 5, "", Now) with { Pinned = true });
        Assert.Equal(EntryKind.Link, Assert.Single(history.Search("", EntryFilter.Links)).Kind);
        Assert.Equal(EntryKind.Text, Assert.Single(history.Search("", EntryFilter.Text)).Kind);
        Assert.Equal(EntryKind.Picture, Assert.Single(history.Search("", EntryFilter.Pinned)).Kind);
        Assert.Empty(history.Search("", EntryFilter.Files));
    }

    [Theory]
    [InlineData("https://example.com/a?b=c", true)]
    [InlineData(" http://localhost:8080 \r\n", true)]
    [InlineData("see https://example.com", false)]
    [InlineData("file:///c:/x", false)]
    [InlineData("C:\\x", false)]
    public void Knows_a_link(string text, bool link) => Assert.Equal(link, Entry.IsLink(text));
}

public class CopyRulesTests
{
    [Fact]
    public void Ordinary_copies_are_kept()
    {
        Assert.True(CopyRules.MayKeep(default, "chrome", []));
        Assert.True(CopyRules.MayKeep(new CopyNotes(false, 1, false), "", ["slack"]));
    }

    [Fact]
    public void Each_private_note_keeps_a_copy_out()
    {
        Assert.False(CopyRules.MayKeep(new CopyNotes(true, null, false), "x", []));
        Assert.False(CopyRules.MayKeep(new CopyNotes(false, 0, false), "x", []));
        Assert.False(CopyRules.MayKeep(new CopyNotes(false, null, true), "x", []));
        Assert.False(CopyRules.MayKeep(new CopyNotes(true, 1, false), "x", []));
    }

    [Fact]
    public void Password_apps_and_chosen_apps_are_kept_out()
    {
        Assert.False(CopyRules.MayKeep(default, "keepassxc", []));
        Assert.False(CopyRules.MayKeep(default, "Slack", ["slack"]));
    }
}

public class DescribeTests
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");
    private static string Title(string text, params string[] words) => Describe.Title(Entry.FromText(text, null, null, "", DateTime.UtcNow), words);

    [Fact]
    public void Title_is_one_line() => Assert.Equal("a b c", Title("\r\n  a\t\tb \n\n c  "));

    [Fact]
    public void Long_text_is_cut() => Assert.Equal(new string('x', 160) + "…", Title(new string('x', 5000)));

    [Fact]
    public void Title_starts_near_a_word_that_is_far_in()
    {
        var title = Title(string.Concat(Enumerable.Repeat("filler words ", 50)) + "the secret recipe", "recipe");
        Assert.StartsWith("…", title);
        Assert.EndsWith("the secret recipe", title);
        Assert.True(title.Length < 60);
    }

    [Fact]
    public void Title_never_splits_an_emoji()
    {
        foreach (var title in new[] { Title(new string('x', 159) + "😀😀😀"), Title(new string('x', 160) + "😀😀"),
            Title(string.Concat(Enumerable.Repeat("😀", 100)) + "word", "word"), Title("a" + string.Concat(Enumerable.Repeat("😀", 100)) + "word", "word") })
            Assert.Equal(title, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(title)));
    }

    [Fact]
    public void Detail_says_app_age_and_size()
    {
        var now = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Edge  ·  5 min ago  ·  3 lines", Describe.Detail(Entry.FromText("a\nb\nc\n", null, null, "msedge", now.AddMinutes(-5)), now, Uk));
        Assert.Equal("just now  ·  20 × 10", Describe.Detail(Entry.FromPicture([1], 20, 10, "", now), now, Uk));
        Assert.Equal("2 Nov 2026", Describe.Age(now.AddDays(-61), now, Uk));
    }

    [Fact]
    public void Files_show_their_names() =>
        Assert.Equal("a.txt, New folder", Describe.Title(Entry.FromFiles([@"C:\x\a.txt", @"D:\New folder\"], "", DateTime.UtcNow), []));
}

public sealed class StoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("clipboard").FullName;
    private readonly List<string> _log = [];

    // A stand-in for Windows' own encryption.
    private static byte[] Flip(byte[] bytes) => bytes.Select(b => (byte)(b ^ 0x5A)).ToArray();

    private HistoryStore Store(Func<byte[], byte[]>? decrypt = null) => new(_folder, Flip, decrypt ?? Flip, (message, _) => _log.Add(message));

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void Everything_comes_back()
    {
        var text = Entry.FromText("héllo 😀", [1, 2], [3], "chrome", DateTime.UtcNow) with { Pinned = true };
        var files = Entry.FromFiles(["a", "b"], "explorer", DateTime.UtcNow);
        Store().Save([text, files]);
        var back = Store().Load();
        Assert.Equal((text.Id, text.Text, text.Key, text.CopiedAt, true), (back[0].Id, back[0].Text, back[0].Key, back[0].CopiedAt, back[0].Pinned));
        Assert.Equal([1, 2], back[0].Html!);
        Assert.Equal(["a", "b"], back[1].Files);
        Assert.Equal(DateTimeKind.Utc, back[0].CopiedAt.Kind);
    }

    [Fact]
    public void Nothing_readable_reaches_the_disk()
    {
        Store().Save([Entry.FromText("find-me", null, null, "", DateTime.UtcNow)]);
        Store().SavePicture("p", Encoding.UTF8.GetBytes("find-me"));
        foreach (var file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("find-me", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
    }

    [Fact]
    public void A_file_that_cannot_be_decrypted_is_set_aside_until_cleared()
    {
        Store().Save([Entry.FromText("x", null, null, "", DateTime.UtcNow)]);
        Assert.Empty(Store(_ => throw new CryptographicException()).Load());
        Assert.True(File.Exists(Path.Combine(_folder, "history.dat.bad")));
        Assert.Single(_log);
        Store().DeleteDamaged();
        Assert.Empty(Directory.EnumerateFiles(_folder));
    }

    [Fact]
    public void A_file_that_is_in_use_is_not_overwritten()
    {
        Store().Save([Entry.FromText("x", null, null, "", DateTime.UtcNow)]);
        var store = Store(_ => throw new IOException());
        Assert.Empty(store.Load());
        store.Save([]);
        Assert.Single(Store().Load());
    }

    [Fact]
    public void Pictures_without_an_entry_are_deleted()
    {
        var store = Store();
        var kept = Entry.FromPicture([1], 1, 1, "", DateTime.UtcNow);
        store.SavePicture(kept.Id, [1]);
        store.SavePicture("other", [2]);
        store.DeleteOtherPictures([kept]);
        Assert.Equal([1], store.ReadPicture(kept.Id)!);
        Assert.Null(store.ReadPicture("other"));
    }
}

public class DibTests
{
    private static byte[] Header(int size, short bits, int compression, int colours, int length)
    {
        var dib = new byte[length];
        BitConverter.GetBytes(size).CopyTo(dib, 0);
        BitConverter.GetBytes(bits).CopyTo(dib, 14);
        BitConverter.GetBytes(compression).CopyTo(dib, 16);
        BitConverter.GetBytes(colours).CopyTo(dib, 32);
        return dib;
    }

    [Theory]
    [InlineData(40, 32, 0, 0, 54)]
    [InlineData(40, 32, 3, 0, 66)]
    [InlineData(40, 8, 0, 0, 1078)]
    [InlineData(40, 8, 0, 2, 62)]
    [InlineData(124, 32, 3, 0, 138)]
    public void Points_at_the_pixels(int size, short bits, int compression, int colours, int expected)
    {
        var file = Dib.ToBitmapFile(Header(size, bits, compression, colours, 4000))!;
        Assert.Equal("BM", Encoding.ASCII.GetString(file, 0, 2));
        Assert.Equal(expected, BitConverter.ToInt32(file, 10));
    }

    [Fact]
    public void Rubbish_is_not_a_picture()
    {
        Assert.Null(Dib.ToBitmapFile([1, 2, 3]));
        Assert.Null(Dib.ToBitmapFile(Header(40, 8, 0, -5, 4000)));
        Assert.Null(Dib.ToBitmapFile(Header(9000, 8, 0, 0, 4000)));
        Assert.Null(Dib.ToBitmapFile(Header(40, 8, 0, 0, 100)));
    }
}
