using Essentials.Core;
using Essentials.Tools.WindowManager.Logic;

namespace Essentials.Tools.WindowManager.Tests;

public class SettingsTests
{
    [Fact]
    public void Settings_survive_saving_and_loading()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = new SettingsStore(Path.Combine(folder.FullName, "settings.json"));
            var before = new WindowSettings { Gap = 12 };
            before.Repair();
            before.Presets[0].Shortcut = "Ctrl+Alt+F5";
            before.LayoutByScreen[@"\\.\DISPLAY2"] = before.Layouts[2].Id;
            before.Shortcuts[WindowAction.Pin] = "Ctrl+Alt+F6";
            store.Save(before);
            var after = store.Load<WindowSettings>();
            after.Repair();
            Assert.Equal(12, after.Gap);
            Assert.Equal(before.Presets.Count, after.Presets.Count);
            Assert.Equal("Ctrl+Alt+F5", after.Presets[0].Shortcut);
            Assert.Equal("Ctrl+Alt+F6", after.Shortcuts[WindowAction.Pin]);
            Assert.Equal(before.Layouts[2].Id, after.LayoutFor(@"\\.\DISPLAY2").Id);
            Assert.Equal(before.Layouts[2].Root.Zones(), after.Layouts[2].Root.Zones());
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void Deleted_presets_stay_deleted_but_a_layout_always_exists()
    {
        var settings = new WindowSettings { Presets = [], Layouts = [], LayoutId = "gone", Gap = -4 };
        settings.Repair();
        Assert.Empty(settings.Presets);
        Assert.NotEmpty(settings.Layouts);
        Assert.Contains(settings.LayoutFor("x"), settings.Layouts);
        Assert.Equal(0, settings.Gap);
    }

    [Fact]
    public void A_deleted_layout_falls_back_to_the_main_one()
    {
        var settings = new WindowSettings();
        settings.Repair();
        settings.LayoutByScreen["b"] = settings.Layouts[1].Id;
        settings.RemoveLayout(settings.Layouts[1]);
        Assert.Equal(settings.LayoutFor("a"), settings.LayoutFor("b"));
        settings.RemoveLayout(settings.LayoutFor("a"));
        Assert.Contains(settings.LayoutFor("a"), settings.Layouts);
    }

    [Fact]
    public void Choosing_a_layout_for_every_screen_replaces_the_ones_set_per_screen()
    {
        var settings = new WindowSettings();
        settings.Repair();
        settings.UseLayout("b", settings.Layouts[1]);
        Assert.Equal(settings.Layouts[0], settings.LayoutFor("a"));
        Assert.Equal(settings.Layouts[1], settings.LayoutFor("b"));
        settings.UseLayout(null, settings.Layouts[2]);
        Assert.Equal(settings.Layouts[2], settings.LayoutFor("a"));
        Assert.Equal(settings.Layouts[2], settings.LayoutFor("b"));
    }

    [Fact]
    public void Default_shortcuts_are_valid_and_differ()
    {
        var settings = new WindowSettings();
        settings.Repair();
        var all = ShortcutPlan.For(settings);
        Assert.Equal(all.Count, all.Select(s => s.Hotkey).Distinct().Count());
        Assert.Equal(9, all.Count(s => s.Zone is not null));
        Assert.All(Enum.GetValues<WindowAction>(), action => Assert.Contains(all, s => s.Action == action));
    }

    [Fact]
    public void Turning_zone_keys_off_removes_only_those()
    {
        var settings = new WindowSettings { ZoneKeys = "" };
        settings.Repair();
        settings.Presets[0].Shortcut = "Ctrl+Alt+F1";
        settings.Presets[1].Shortcut = "nonsense";
        var all = ShortcutPlan.For(settings);
        Assert.DoesNotContain(all, s => s.Zone is not null);
        Assert.Equal(settings.Presets[0], Assert.Single(all, s => s.Preset is not null).Preset);
    }

    [Fact]
    public void The_same_shortcut_twice_is_named_as_a_clash()
    {
        var settings = new WindowSettings();
        settings.Repair();
        settings.Presets[0].Shortcut = settings.Shortcuts[WindowAction.Pin];
        Assert.Equal("Pin or unpin", ShortcutPlan.UsedBy(settings, settings.Presets[0].Shortcut, except: settings.Presets[0]));
        Assert.Null(ShortcutPlan.UsedBy(settings, "Ctrl+Alt+F9", except: null));
        Assert.Equal("Zone 3", ShortcutPlan.UsedBy(settings, "Ctrl+Alt+Shift+3", except: null));
    }

    [Theory]
    [InlineData("1920", 1920)]
    [InlineData(" 800 ", 800)]
    [InlineData("99", null)]
    [InlineData("20000", null)]
    [InlineData("12.5", null)]
    [InlineData("", null)]
    public void Only_sensible_sizes_are_accepted(string text, int? expected) =>
        Assert.Equal(expected, SizePreset.ParseLength(text));
}
