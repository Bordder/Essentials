using System.Globalization;
using Essentials.Tools.AppLauncher;

namespace AppLauncher.Tests;

public class MatcherTests
{
    private static double Score(string query, string name) => Matcher.Match(query, name)?.Score ?? 0;

    [Theory]
    [InlineData("chr", "Google Chrome")]
    [InlineData("vsc", "Visual Studio Code")]
    [InlineData("vscode", "Visual Studio Code")]
    [InlineData("visualstudio", "Visual Studio 2022")]
    [InlineData("vs22", "Visual Studio 2022")]
    [InlineData("code visual", "Visual Studio Code")]
    [InlineData("7zip", "7-Zip File Manager")]
    [InlineData("notepad++", "Notepad++")]
    [InlineData("pokemon", "Pokémon Launcher")]
    [InlineData("CHROME", "google chrome")]
    [InlineData("chorme", "Google Chrome")]
    [InlineData("dscrd", "Discord")]
    [InlineData("shop", "Photoshop")]
    [InlineData("pp", "PowerPoint")]
    public void Finds(string query, string name) => Assert.NotNull(Matcher.Match(query, name));

    [Theory]
    [InlineData("xyz", "Google Chrome")]
    [InlineData("chrome steam", "Google Chrome")]
    [InlineData("oo", "Notion")]
    [InlineData("ge", "Google Chrome")]
    [InlineData("", "Google Chrome")]
    [InlineData("!!", "Google Chrome")]
    public void Does_not_find(string query, string name) => Assert.Null(Matcher.Match(query, name));

    [Fact]
    public void Better_kinds_of_match_score_higher()
    {
        double[] scores =
        [
            Score("steam", "Steam"), Score("steam", "Steam Deck Tool"), Score("steam", "Clean Steam"),
            Score("steam", "Some Tool Extra App Manager"), Score("steam", "Upsteam"), Score("staem", "Steam"),
        ];
        Assert.Equal(scores.OrderDescending(), scores);
        Assert.Equal(scores.Length, scores.Distinct().Count());
        Assert.All(scores, s => Assert.True(s > 0));
    }

    [Fact]
    public void Reports_the_matched_letters()
    {
        Assert.Equal([0, 7, 14], Matcher.Match("vsc", "Visual Studio Code")!.Positions);
        Assert.Equal([7, 8, 9], Matcher.Match("chr", "Google Chrome")!.Positions);
    }

    [Fact]
    public void Long_text_does_not_hang()
    {
        var name = string.Join(' ', Enumerable.Repeat("aaaa", 60));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Matcher.Match(new string('a', 60) + "b", name);
        Assert.True(watch.ElapsedMilliseconds < 500);
    }
}

public class CalculatorTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    [Theory]
    [InlineData("2+2", "4")]
    [InlineData("2 + 3 * 4", "14")]
    [InlineData("(2+3)*4", "20")]
    [InlineData("0.1+0.2", "0.3")]
    [InlineData("10/4", "2.5")]
    [InlineData("-3+5", "2")]
    [InlineData("2^3^2", "512")]
    [InlineData("-2^2", "-4")]
    [InlineData("2^-1", "0.5")]
    [InlineData("20% of 150", "30")]
    [InlineData("50%", "0.5")]
    [InlineData("200+10%", "220")]
    [InlineData("200-10%", "180")]
    [InlineData("sqrt(16)+1", "5")]
    [InlineData("2(3+4)", "14")]
    [InlineData("2pi", "6.28318530717959")]
    [InlineData("1,000*2", "2,000")]
    [InlineData("=5*5=", "25")]
    [InlineData("6×7", "42")]
    [InlineData("9 ÷ 3", "3")]
    [InlineData("17 mod 5", "2")]
    [InlineData("1234*1000", "1,234,000")]
    [InlineData("1.5e3*2", "3,000")]
    public void Works_out(string text, string expected)
    {
        Assert.True(Calculator.TryEvaluate(text, English, out var answer));
        Assert.Equal(expected, answer);
    }

    [Theory]
    [InlineData("")]
    [InlineData("42")]
    [InlineData("-5")]
    [InlineData("steam")]
    [InlineData("7-zip")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("2 3")]
    [InlineData("1/0")]
    [InlineData("sqrt(-1)")]
    [InlineData("pi")]
    [InlineData("e")]
    [InlineData("9^9^9")]
    [InlineData("c++")]
    [InlineData("1,2+3")]
    public void Ignores(string text) => Assert.False(Calculator.TryEvaluate(text, English, out _));

    [Fact]
    public void Follows_the_decimal_comma_of_the_culture()
    {
        Assert.True(Calculator.TryEvaluate("1,5*3", German, out var answer));
        Assert.Equal("4,5", answer);
    }

    [Fact]
    public void Deep_brackets_do_not_crash() =>
        Assert.False(Calculator.TryEvaluate(new string('(', 50_000) + "1", English, out _));
}

public class AddressTests
{
    [Theory]
    [InlineData("github.com", "https://github.com")]
    [InlineData("  www.bbc.co.uk/news ", "https://www.bbc.co.uk/news")]
    [InlineData("https://example.com/a?b=c", "https://example.com/a?b=c")]
    [InlineData("localhost:3000", "http://localhost:3000")]
    [InlineData("192.168.1.1", "http://192.168.1.1")]
    public void Recognises_web_addresses(string text, string expected) => Assert.Equal(expected, Address.Web(text));

    [Theory]
    [InlineData("steam")]
    [InlineData("notepad.exe")]
    [InlineData("notes.txt")]
    [InlineData("node.js")]
    [InlineData("two words.com")]
    [InlineData("1.5")]
    [InlineData("999.1.1.1")]
    [InlineData("file:///c:/windows")]
    [InlineData("javascript:alert(1)")]
    [InlineData("me@example.com")]
    public void Leaves_other_text_alone(string text) => Assert.Null(Address.Web(text));

    [Theory]
    [InlineData(@"C:\Games", @"C:\Games")]
    [InlineData("\"D:\\My Files\\a.txt\"", @"D:\My Files\a.txt")]
    [InlineData(@"\\nas\films", @"\\nas\films")]
    [InlineData("c:", @"c:\")]
    public void Recognises_paths(string text, string expected) => Assert.Equal(expected, Address.FilePath(text, s => s));

    [Fact]
    public void Expands_variables() =>
        Assert.Equal(@"C:\Me\x", Address.FilePath(@"%me%\x", s => s.Replace("%me%", @"C:\Me")));

    [Theory]
    [InlineData("steam")]
    [InlineData("50%")]
    [InlineData("%nope%")]
    public void Leaves_non_paths_alone(string text) => Assert.Null(Address.FilePath(text, s => s));

    [Fact]
    public void Search_links_are_escaped()
    {
        Assert.Equal("https://www.google.com/search?q=a%20%26%20b", Address.Search(SearchEngine.Google, "a & b"));
        Assert.Null(Address.Search(SearchEngine.Off, "a"));
    }
}

public class UsageTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Recent_use_counts_more_than_old_use()
    {
        var usage = new UsageLog();
        for (var i = 0; i < 5; i++) usage.Record("old", "", Now.AddDays(-120));
        for (var i = 0; i < 2; i++) usage.Record("new", "", Now);
        Assert.True(usage.Weight("new", Now) > usage.Weight("old", Now));
        Assert.Equal(0, usage.Weight("never", Now));
    }

    [Fact]
    public void Remembers_the_last_pick_for_a_query()
    {
        var usage = new UsageLog();
        usage.Record("a", " CH ", Now);
        Assert.True(usage.IsPickFor("a", "ch"));
        usage.Record("b", "ch", Now);
        Assert.False(usage.IsPickFor("a", "ch"));
        Assert.True(usage.IsPickFor("b", "ch"));
    }

    [Fact]
    public void Forgets_the_least_used_when_full()
    {
        var usage = new UsageLog();
        for (var i = 0; i < 3; i++) usage.Record("favourite", "f", Now);
        for (var i = 0; i < UsageLog.MaxEntries + 50; i++) usage.Record($"x{i}", $"q{i}", Now);
        Assert.True(usage.Apps.Count <= UsageLog.MaxEntries);
        Assert.True(usage.Picks.Count <= UsageLog.MaxEntries);
        Assert.True(usage.Weight("favourite", Now) > 0);
    }

    [Fact]
    public void A_clock_set_back_does_not_inflate_weights()
    {
        var usage = new UsageLog();
        usage.Record("a", "", Now.AddYears(5));
        Assert.True(usage.Weight("a", Now) <= 1);
    }
}

public class SearcherTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
    private readonly LauncherSettings _settings = new();
    private readonly UsageLog _usage = new();
    private readonly List<LaunchItem> _items =
    [
        App("Google Chrome"), App("Character Map"), App("Steam"), App("Paint.net"), App("Word"),
        new("setting:display", "Display", "Windows setting", ItemKind.Setting, "ms-settings:display") { Keywords = "monitor resolution hdr" },
    ];

    private static LaunchItem App(string name) => new("app:" + name, name, "App", ItemKind.App, name);

    private IReadOnlyList<SearchResult> Search(string query) =>
        Searcher.Search(query, _items, _usage, _settings, Now, CultureInfo.GetCultureInfo("en-US"), s => s);

    [Fact]
    public void Sums_work_when_Windows_has_no_digit_grouping_symbol()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.NumberFormat.NumberGroupSeparator = "";
        var answer = Searcher.Search("1000*2", _items, _usage, _settings, Now, culture, s => s)[0];
        Assert.Equal("2000", answer.Item.Name);
    }

    [Fact]
    public void Learns_which_app_you_mean()
    {
        Assert.Equal("Character Map", Search("ch")[0].Item.Name);
        _usage.Record("app:Google Chrome", "ch", Now);
        Assert.Equal("Google Chrome", Search("ch")[0].Item.Name);
    }

    [Fact]
    public void Frequent_use_lifts_a_word_match_over_a_prefix_match()
    {
        for (var i = 0; i < 10; i++) _usage.Record("app:Google Chrome", "", Now);
        Assert.Equal("Google Chrome", Search("ch")[0].Item.Name);
    }

    [Fact]
    public void Finds_settings_by_what_they_do_but_marks_no_letters()
    {
        var hit = Search("resolution")[0];
        Assert.Equal("Display", hit.Item.Name);
        Assert.Empty(hit.Positions);
    }

    [Fact]
    public void One_or_two_letters_do_not_search_the_extra_words() =>
        Assert.DoesNotContain(Search("hd"), r => r.Item.Name == "Display");

    [Fact]
    public void Sum_comes_first()
    {
        var hit = Search("2+2")[0];
        Assert.Equal(ItemKind.Answer, hit.Item.Kind);
        Assert.Equal("4", hit.Item.Name);
    }

    [Fact]
    public void Address_comes_first_unless_an_app_has_that_name()
    {
        Assert.Equal(ItemKind.Web, Search("github.com")[0].Item.Kind);
        Assert.Equal("Paint.net", Search("paint.net")[0].Item.Name);
        Assert.Contains(Search("paint.net"), r => r.Item.Target == "https://paint.net");
    }

    [Fact]
    public void Web_search_is_last_and_can_be_off()
    {
        Assert.Equal("https://www.google.com/search?q=steam", Search("steam")[^1].Item.Target);
        _settings.WebSearch = SearchEngine.Off;
        Assert.DoesNotContain(Search("steam"), r => r.Item.Kind == ItemKind.Web);
        Assert.Empty(Search("qqqq"));
    }

    [Fact]
    public void Empty_box_shows_pinned_then_most_used()
    {
        Assert.Empty(Search(""));
        _settings.Pinned.Add("app:Word");
        _settings.Pinned.Add("app:Gone");
        _usage.Record("app:Steam", "s", Now);
        _usage.Record("app:Steam", "s", Now);
        _usage.Record("app:Google Chrome", "c", Now);
        _usage.Record("app:Word", "w", Now);
        Assert.Equal(["Word", "Steam", "Google Chrome"], Search(" ").Select(r => r.Item.Name));
    }

    [Fact]
    public void Hidden_items_never_show()
    {
        _settings.Hidden.Add(new HiddenItem { Id = "app:Steam", Name = "Steam" });
        _settings.Pinned.Add("app:Steam");
        Assert.DoesNotContain(Search("steam"), r => r.Item.Id == "app:Steam");
        Assert.Empty(Search(""));
    }

    [Fact]
    public void Settings_can_be_left_out()
    {
        _settings.ShowWindowsSettings = false;
        Assert.DoesNotContain(Search("display"), r => r.Item.Kind == ItemKind.Setting);
    }

    [Fact]
    public void Result_count_is_limited()
    {
        for (var i = 0; i < 100; i++) _items.Add(App($"Steam tool {i}"));
        Assert.Equal(Searcher.MaxResults, Search("steam").Count);
        Assert.Equal(ItemKind.Web, Search("steam")[^1].Item.Kind);
    }
}

public class CatalogueTests
{
    private static LaunchItem App(string id, string name, string? target = null, ItemKind kind = ItemKind.App) => new(id, name, "", kind, target ?? id);

    [Fact]
    public void The_same_app_from_two_places_shows_once()
    {
        var merged = ItemMerger.Merge(
            [[App("steam:1", "Portal 2", kind: ItemKind.Game)], [App("a", "portal 2"), App("b", "Tool"), App("c", "Tool")], [App("d", "Tool")]]);
        Assert.Equal(["steam:1", "b", "c"], merged.Select(i => i.Id));
    }

    [Theory]
    [InlineData("Uninstall Thing")]
    [InlineData("Thing Uninstall")]
    [InlineData("")]
    public void Uninstallers_are_left_out(string name) => Assert.Empty(ItemMerger.Merge([[App("a", name)]]));

    [Fact]
    public void An_uninstaller_app_people_want_stays() =>
        Assert.Single(ItemMerger.Merge([[App("a", "Revo Uninstaller", "x")]]));

    [Fact]
    public void Built_in_items_are_complete_and_unique()
    {
        var all = BuiltIns.All;
        Assert.Equal(all.Count, all.Select(i => i.Id).Distinct().Count());
        Assert.All(all.Where(i => i.Kind == ItemKind.Setting), i => Assert.StartsWith("ms-settings:", i.Target));
        Assert.All(all.Where(i => i.Target is "restart" or "shutdown" or "signout"), i => Assert.True(i.NeedsConfirming));
        Assert.Equal(3, all.Count(i => i.NeedsConfirming));
    }

    [Fact]
    public void Custom_shortcuts_become_items()
    {
        var item = new CustomShortcut { Name = "Server", Target = @"C:\s.exe", Arguments = "-x" }.ToItem();
        Assert.Equal(("Server", @"C:\s.exe", "-x"), (item.Name, item.Target, item.Arguments));
        Assert.Equal(@"C:\s.exe", item.Location);
        Assert.Null(new CustomShortcut { Name = "Site", Target = "https://a.com" }.ToItem().Location);
    }
}

public class GameTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private string Make(string path, string text)
    {
        var full = Path.Combine(_folder.FullName, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }
    public void Dispose() => _folder.Delete(true);

    [Fact]
    public void Reads_steam_games_from_every_library()
    {
        var second = Path.Combine(_folder.FullName, "second");
        Make("steamapps/libraryfolders.vdf",
            $$"""
            "libraryfolders"
            {
              "0" { "path" "{{_folder.FullName.Replace("\\", "\\\\")}}" "apps" { "620" "1" } }
              "1" { "path" "{{second.Replace("\\", "\\\\")}}" }
              "2" { "path" "/not/there" }
            }
            """);
        Make("steamapps/appmanifest_620.acf", "\"AppState\"\n{\n\t\"appid\"\t\t\"620\"\n\t\"name\"\t\t\"Portal \\\"2\\\"\"\n\t\"installdir\"\t\t\"Portal 2\"\n}");
        Make("steamapps/appmanifest_228980.acf", "\"AppState\" { \"appid\" \"228980\" \"name\" \"Steamworks Common Redistributables\" }");
        Make("steamapps/appmanifest_9.acf", "\"AppState\" { \"appid\" ");
        Make("second/steamapps/appmanifest_70.acf", "\"AppState\" { \"appid\" \"70\" \"name\" \"Half-Life\" \"installdir\" \"HL\" }");
        var icon = Make("appcache/librarycache/620/0123456789abcdef0123456789abcdef01234567.jpg", "x");

        var games = GameLibraries.Steam(_folder.FullName).OrderBy(g => g.Name).ToList();
        Assert.Equal(["Half-Life", "Portal \"2\""], games.Select(g => g.Name));
        Assert.Equal("steam://rungameid/620", games[1].Target);
        Assert.Equal(icon, games[1].IconPath);
        Assert.Equal(Path.Combine(_folder.FullName, "steamapps", "common", "Portal 2"), games[1].Location);
        Assert.All(games, g => Assert.Equal(ItemKind.Game, g.Kind));
    }

    [Fact]
    public void Reads_epic_games_and_skips_add_ons_and_damaged_files()
    {
        Make("a.item", """{"DisplayName":"Fortnite","CatalogNamespace":"fn","CatalogItemId":"id1","AppName":"Fortnite","MainGameAppName":"Fortnite","InstallLocation":"C:\\G\\F","LaunchExecutable":"F/x.exe","bIsApplication":true}""");
        Make("b.item", """{"DisplayName":"Extra","CatalogNamespace":"fn","CatalogItemId":"id2","AppName":"Extra","MainGameAppName":"Fortnite","bIsApplication":false}""");
        Make("c.item", "{ nope");
        Make("d.item", "[1]");
        var game = Assert.Single(GameLibraries.Epic(_folder.FullName));
        Assert.Equal("Fortnite", game.Name);
        Assert.Equal("com.epicgames.launcher://apps/fn%3Aid1%3AFortnite?action=launch&silent=true", game.Target);
    }

    [Fact]
    public void Missing_launchers_give_nothing()
    {
        Assert.Empty(GameLibraries.Steam("/nope"));
        Assert.Empty(GameLibraries.Epic("/nope"));
    }
}
