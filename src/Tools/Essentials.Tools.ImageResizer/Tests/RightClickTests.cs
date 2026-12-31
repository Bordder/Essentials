namespace Essentials.ImageResizer.Tests;

public class RightClickTests
{
    private readonly ResizerSettings _settings = new();

    [Fact]
    public void Each_size_is_an_entry_and_the_last_one_asks()
    {
        var entries = RightClickEntries.For(_settings);
        Assert.Equal(["Small (1280 × 720)", "Medium (1920 × 1080)", "Large (3840 × 2160)", "Square (1080 × 1080)", "Half (50%)", "Choose a size..."],
            entries.Select(e => e.Text));
        Assert.All(entries, e => Assert.Equal(PictureFiles.Extensions, e.AppliesTo));
        Assert.All(entries, e => Assert.Matches("^[A-Za-z0-9-]+$", e.Action));
    }

    [Fact]
    public void An_action_leads_back_to_its_size()
    {
        var actions = RightClickEntries.For(_settings).Select(e => e.Action).ToArray();
        Assert.Equal(_settings.Sizes, actions[..^1].Select(a => RightClickEntries.Find(_settings, a)));
        Assert.Null(RightClickEntries.Find(_settings, actions[^1]));
    }

    [Theory]
    [InlineData("size-99")]
    [InlineData("size--1")]
    [InlineData("size-x")]
    [InlineData("")]
    public void An_unknown_action_asks_instead_of_guessing(string action) => Assert.Null(RightClickEntries.Find(_settings, action));

    [Fact]
    public void A_long_list_leaves_room_for_the_entry_that_asks()
    {
        // Explorer drops everything past 16 entries in a submenu.
        _settings.Sizes = [.. Enumerable.Range(1, 40).Select(i => new SizePreset($"S{i}", i, 0))];
        var entries = RightClickEntries.For(_settings);
        Assert.Equal(16, entries.Length);
        Assert.Equal("choose", entries[^1].Action);
    }

    [Fact]
    public void An_ampersand_shows_instead_of_becoming_a_shortcut()
    {
        _settings.Sizes = [new("Web & mail", 800, 0)];
        Assert.Equal("Web && mail (800 wide)", RightClickEntries.For(_settings)[0].Text);
    }

    [Fact]
    public void A_name_that_is_the_size_is_not_said_twice()
    {
        _settings.Sizes = [new("800 wide", 800, 0)];
        Assert.Equal("800 wide", RightClickEntries.For(_settings)[0].Text);
    }
}
