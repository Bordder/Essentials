using Essentials.Tools.WindowManager.Logic;

namespace Essentials.Tools.WindowManager.Tests;

public class ArrangementTests
{
    private static SavedWindow Saved(string app, string title) => new() { App = app, Title = title, Width = 100, Height = 100 };

    [Fact]
    public void Same_title_wins_then_the_same_app_and_nothing_is_used_twice()
    {
        SavedWindow[] saved = [Saved("code", "old name"), Saved("code", "notes"), Saved("chrome", "Mail"), Saved("game", "Game")];
        OpenWindow[] open = [new(1, "code", "notes"), new(2, "Code", "new name"), new(3, "chrome", "News"), new(4, "other", "Mail")];
        var matches = Arrangement.Match(saved, open);
        Assert.Equal([(nint)2, 1, 3, null], matches.Select(m => (nint?)m));
    }
}

public class WindowFilterTests
{
    private static WindowFacts Normal => new("Notes", "Notepad", Visible: true, Cloaked: false, Owned: false, ToolWindow: false, AppWindow: false, NoActivate: false);

    [Fact]
    public void Ordinary_windows_show() => Assert.True(WindowFilter.Shows(Normal));

    [Fact]
    public void Things_nobody_calls_a_window_do_not()
    {
        Assert.False(WindowFilter.Shows(Normal with { Visible = false }));
        Assert.False(WindowFilter.Shows(Normal with { Title = "" }));
        Assert.False(WindowFilter.Shows(Normal with { Cloaked = true }));
        Assert.False(WindowFilter.Shows(Normal with { Owned = true }));
        Assert.False(WindowFilter.Shows(Normal with { ToolWindow = true }));
        Assert.False(WindowFilter.Shows(Normal with { NoActivate = true }));
        Assert.False(WindowFilter.Shows(Normal with { Class = "Progman" }));
        Assert.False(WindowFilter.Shows(Normal with { Class = "Shell_TrayWnd" }));
    }

    [Fact]
    public void Owned_windows_that_ask_for_a_taskbar_button_show() =>
        Assert.True(WindowFilter.Shows(Normal with { Owned = true, AppWindow = true }));
}
