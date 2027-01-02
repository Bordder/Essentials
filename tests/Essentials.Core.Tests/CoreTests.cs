using Essentials.Core;

namespace Essentials.Core.Tests;

public class FakeTool(string id) : ITool
{
    public FakeTool() : this("clips") { }
    public string Id => id;
    public Func<object> View { get; init; } = () => new object();
    public void Start(IToolContext context) { }
    public object CreateView() => View();
    public void Stop() { }
}

public class UnknownTool : FakeTool { public UnknownTool() : base("nope") { } }
public class ExplodingTool : FakeTool { public ExplodingTool() => throw new InvalidOperationException("boom"); }

public class MenuTests
{
    [Fact]
    public void Shows_every_tool_and_counts_only_built_ones()
    {
        var menu = new MenuModel([new FakeTool("clips")]);
        Assert.Equal(13, menu.Visible.Count);
        Assert.Equal("1 of 13 tools built", menu.Summary);
        Assert.Equal("clips", Assert.Single(menu.All, e => e.IsBuilt).Info.Id);
    }

    [Fact]
    public void Move_stops_at_both_ends()
    {
        var menu = new MenuModel([]);
        menu.Move(-1);
        Assert.Equal(menu.All[0], menu.Selected);
        menu.Move(3);
        Assert.Equal(menu.All[3], menu.Selected);
        menu.Move(100);
        Assert.Equal(menu.All[^1], menu.Selected);
    }

    [Theory]
    [InlineData("fan speed", "hardware-monitor")]
    [InlineData("RAR", "archives")]
    [InlineData("  blur ", "screenshots")]
    [InlineData("pin", "window-manager")]
    public void Search_finds_tools_by_what_they_do(string query, string id)
    {
        var menu = new MenuModel([]) { Query = query };
        Assert.Contains(menu.Visible, e => e.Info.Id == id);
        Assert.Contains(menu.Selected, menu.Visible);
    }

    [Fact]
    public void Search_without_matches_keeps_the_page_and_recovers()
    {
        var menu = new MenuModel([]);
        menu.Move(2);
        var before = menu.Selected;
        menu.Query = "zzzz";
        Assert.True(menu.HasNoMatches);
        menu.Move(1);
        Assert.Equal(before, menu.Selected);
        menu.Query = "";
        Assert.False(menu.HasNoMatches);
        Assert.Equal(13, menu.Visible.Count);
        Assert.Equal(before, menu.Selected);
    }

    [Fact]
    public void Unbuilt_tool_does_not_open()
    {
        var entry = new MenuModel([]).All[0];
        Assert.Null(entry.Open());
        Assert.False(entry.IsOpen);
    }

    [Fact]
    public void Open_view_is_kept_until_closed()
    {
        var entry = new MenuModel([new FakeTool("clips")]).All[^1];
        entry.Open();
        var view = entry.View;
        entry.Open();
        Assert.Same(view, entry.View);
        entry.Close();
        Assert.False(entry.IsOpen);
    }

    [Fact]
    public void Failing_tool_reports_the_problem_and_can_be_retried()
    {
        var fail = true;
        var tool = new FakeTool("clips") { View = () => fail ? throw new InvalidOperationException("no codec") : new object() };
        var entry = new MenuModel([tool]).All.Single(e => e.IsBuilt);
        Assert.NotNull(entry.Open());
        Assert.False(entry.IsOpen);
        Assert.Contains("no codec", entry.Problem);
        fail = false;
        Assert.Null(entry.Open());
        Assert.True(entry.IsOpen);
        Assert.Null(entry.Problem);
    }
}

public class CatalogTests
{
    [Fact]
    public void Ids_are_unique_and_every_entry_is_complete()
    {
        Assert.Equal(ToolCatalog.All.Count, ToolCatalog.All.Select(t => t.Id).Distinct().Count());
        Assert.All(ToolCatalog.All, t =>
        {
            Assert.NotEmpty(t.Features);
            Assert.All([t.Name, t.Summary, t.Needs, t.Limit, t.Icon], s => Assert.False(string.IsNullOrWhiteSpace(s)));
        });
    }
}

public class LoaderTests
{
    [Fact]
    public void Bad_tools_are_logged_and_skipped()
    {
        var log = new List<string>();
        var tools = ToolLoader.Create(
            [typeof(ExplodingTool), typeof(UnknownTool), typeof(FakeTool), typeof(FakeTool)], (m, _) => log.Add(m));
        Assert.Equal("clips", Assert.Single(tools).Id);
        Assert.Equal(3, log.Count);
    }

    [Fact]
    public void Finds_tools_by_file_name_and_ignores_other_dlls()
    {
        var folder = Directory.CreateTempSubdirectory();
        var assembly = typeof(FakeTool).Assembly.Location;
        File.Copy(assembly, Path.Combine(folder.FullName, "Unrelated.dll"));
        Assert.Empty(ToolLoader.LoadFrom(folder.FullName, (_, _) => { }));
        File.Copy(assembly, Path.Combine(folder.FullName, "Essentials.Tools.Fake.dll"));
        Assert.Equal("clips", Assert.Single(ToolLoader.LoadFrom(folder.FullName, (_, _) => { })).Id);
        folder.Delete(true);
    }

    [Fact]
    public void A_damaged_dll_does_not_stop_loading()
    {
        var folder = Directory.CreateTempSubdirectory();
        File.WriteAllText(Path.Combine(folder.FullName, "Essentials.Tools.Broken.dll"), "not a dll");
        var log = new List<string>();
        Assert.Empty(ToolLoader.LoadFrom(folder.FullName, (m, _) => log.Add(m)));
        Assert.Single(log);
        folder.Delete(true);
    }
}

public class SettingsTests : IDisposable
{
    public class Sample { public int Size { get; set; } = 5; public DayOfWeek Day { get; set; } }

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private string File_ => Path.Combine(_folder.FullName, "deep", "settings.json");

    [Fact]
    public void Missing_file_gives_defaults_and_saved_values_come_back()
    {
        var store = new SettingsStore(File_);
        Assert.Equal(5, store.Load<Sample>().Size);
        store.Save(new Sample { Size = 9, Day = DayOfWeek.Friday });
        Assert.Equal(9, store.Load<Sample>().Size);
        Assert.Contains("Friday", File.ReadAllText(File_));
    }

    [Fact]
    public void Damaged_file_is_kept_aside()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "{ oops");
        Assert.Equal(5, new SettingsStore(File_).Load<Sample>().Size);
        Assert.Equal("{ oops", File.ReadAllText(File_ + ".bad"));
    }

    public void Dispose() => _folder.Delete(true);
}

public class HotkeyTests
{
    /// <summary>The shortcut boxes save a pressed key as text. The number pad used to come back as letters.</summary>
    [Fact]
    public void A_pressed_key_never_turns_into_another_one()
    {
        for (var key = 1; key < 256; key++)
        {
            var pressed = new Hotkey(HotkeyModifiers.Ctrl, key);
            if (Hotkey.TryParse(pressed.ToString(), out var saved)) Assert.Equal(pressed, saved);
        }
        Assert.True(Hotkey.TryParse(new Hotkey(HotkeyModifiers.Ctrl, 0x61).ToString(), out _));
    }

    [Theory]
    [InlineData("ctrl + shift+s", "Ctrl+Shift+S")]
    [InlineData("Win+Alt+F12", "Alt+Win+F12")]
    [InlineData("PrintScreen", "PrintScreen")]
    [InlineData("F1", "F1")]
    [InlineData("Alt+Space", "Alt+Space")]
    [InlineData("Ctrl+num1", "Ctrl+Num1")]
    [InlineData("Ctrl+NumPlus", "Ctrl+NumPlus")]
    public void Parses_and_prints(string text, string expected)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey));
        Assert.Equal(expected, hotkey.ToString());
        Assert.True(Hotkey.TryParse(hotkey.ToString(), out var again));
        Assert.Equal(hotkey, again);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("S")]
    [InlineData("Shift+S")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Ctrl+S")]
    [InlineData("Hyper+S")]
    [InlineData("Ctrl+F25")]
    public void Rejects(string? text) => Assert.False(Hotkey.TryParse(text, out _));
}
