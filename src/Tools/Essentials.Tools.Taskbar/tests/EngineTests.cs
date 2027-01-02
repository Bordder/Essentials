using Essentials.Core;

namespace Essentials.Tools.Taskbar.Tests;

/// <summary>Stands in for the registry. It can refuse a value or put it back, as Windows does for protected ones.</summary>
public sealed class FakeWindows : IWindowsSettings
{
    public Dictionary<SettingKey, int> Values { get; } = [];
    public HashSet<SettingKey> Refused { get; } = [];
    public HashSet<SettingKey> Ignored { get; } = [];
    public HashSet<SettingKey> Unreadable { get; } = [];
    public List<IReadOnlyCollection<SettingKey>> Announced { get; } = [];
    public Action? BeforeWrite { get; set; }

    public int? Read(SettingKey key) =>
        Unreadable.Contains(key) ? throw new InvalidDataException("not a number") : Values.TryGetValue(key, out var value) ? value : null;

    public void Write(SettingKey key, int? value)
    {
        BeforeWrite?.Invoke();
        if (Refused.Contains(key)) throw new UnauthorizedAccessException();
        if (Ignored.Contains(key)) return;
        if (value is { } number) Values[key] = number;
        else Values.Remove(key);
    }

    public void Announce(IReadOnlyCollection<SettingKey> changed) => Announced.Add(changed);
}

public sealed class EngineTests : IDisposable
{
    private static readonly WindowsVersion New11 = new(26200, 9445);

    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private readonly FakeWindows _windows = new();

    private string File => Path.Combine(_folder, "settings.json");
    private SettingsEngine Engine(WindowsVersion? version = null) => new(_windows, new SettingsStore(File), version ?? New11);
    private static Setting Get(string id) => SettingsList.All.Single(s => s.Id == id);
    private static Choice Pick(string id, int value) => Get(id).Choices.Single(c => c.Value == value);

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void A_backup_brings_back_its_changes_and_takes_back_later_ones()
    {
        var engine = Engine();
        engine.Change(Get("position"), Pick("position", 1));
        var saved = engine.ChangedValues();
        Assert.Equal(new() { ["position"] = 1 }, saved);

        engine.RestoreOriginals();
        var other = Get("auto-hide");
        engine.Change(other, other.Choices.First(c => c.Value != engine.Read(other).Value));
        Assert.Null(engine.ApplyChangedValues(saved).Problem);

        Assert.Equal(1, engine.Read(Get("position")).Value);
        Assert.Equal(new() { ["position"] = 1 }, engine.ChangedValues());
        engine.ApplyChangedValues([]);
        Assert.False(engine.CanRestore);
    }

    [Fact]
    public void Missing_value_reads_as_the_Windows_default()
    {
        Assert.Equal("Bottom", Engine().Read(Get("position")).Selected?.Label);
    }

    [Fact]
    public void Value_nobody_knows_selects_nothing()
    {
        _windows.Values[Get("position").Key] = 9;
        Assert.Null(Engine().Read(Get("position")).Selected);
    }

    [Fact]
    public void Change_writes_the_value_and_tells_Windows_once()
    {
        var result = Engine().Change(Get("position"), Pick("position", 1));
        Assert.Null(result.Problem);
        Assert.Equal(1, _windows.Values[Get("position").Key]);
        Assert.Equal([Get("position").Key], Assert.Single(_windows.Announced));
    }

    [Fact]
    public void Undo_removes_a_value_that_was_not_there_before()
    {
        var engine = Engine();
        engine.Change(Get("position"), Pick("position", 1));
        engine.UndoLast();
        Assert.Empty(_windows.Values);
        Assert.False(engine.CanUndo);
    }

    [Fact]
    public void Undo_goes_back_one_change_at_a_time()
    {
        var engine = Engine();
        engine.Change(Get("position"), Pick("position", 1));
        engine.Change(Get("position"), Pick("position", 2));
        engine.UndoLast();
        Assert.Equal(1, _windows.Values[Get("position").Key]);
        Assert.True(engine.CanUndo);
    }

    [Fact]
    public void Originals_survive_a_restart_and_keep_the_first_value()
    {
        _windows.Values[Get("alignment").Key] = 0;
        Engine().Change(Get("alignment"), Pick("alignment", 1));
        Engine().Change(Get("alignment"), Pick("alignment", 0));
        Engine().Change(Get("alignment"), Pick("alignment", 1));
        Engine().Change(Get("position"), Pick("position", 1));

        var later = Engine();
        Assert.True(later.CanRestore);
        Assert.Null(later.RestoreOriginals().Problem);
        Assert.Equal(0, Assert.Single(_windows.Values).Value);
        Assert.False(later.CanRestore);
        Assert.False(Engine().CanRestore);
    }

    [Fact]
    public void Original_is_on_disk_before_Windows_is_touched()
    {
        var saved = false;
        _windows.BeforeWrite = () => saved = System.IO.File.Exists(File) && System.IO.File.ReadAllText(File).Contains("position");
        Engine().Change(Get("position"), Pick("position", 1));
        Assert.True(saved);
    }

    [Fact]
    public void Nothing_is_changed_when_the_original_cannot_be_saved()
    {
        Directory.CreateDirectory(File + ".tmp"); // makes the save fail
        var result = Engine().Change(Get("position"), Pick("position", 1));
        Assert.NotNull(result.Problem);
        Assert.Empty(_windows.Values);
    }

    [Fact]
    public void Refused_change_is_reported_and_leaves_nothing_to_undo()
    {
        _windows.Refused.Add(Get("position").Key);
        var engine = Engine();
        Assert.Contains("Position", engine.Change(Get("position"), Pick("position", 1)).Problem);
        Assert.False(engine.CanUndo);
        Assert.False(engine.CanRestore);
    }

    [Fact]
    public void Silently_ignored_change_is_reported()
    {
        _windows.Ignored.Add(Get("position").Key);
        Assert.NotNull(Engine().Change(Get("position"), Pick("position", 1)).Problem);
    }

    [Fact]
    public void Failed_restore_keeps_the_original_for_another_try()
    {
        var engine = Engine();
        engine.Change(Get("position"), Pick("position", 1));
        engine.Change(Get("alignment"), Pick("alignment", 0));
        _windows.Refused.Add(Get("position").Key);
        Assert.NotNull(engine.RestoreOriginals().Problem);
        Assert.False(_windows.Values.ContainsKey(Get("alignment").Key));
        _windows.Refused.Clear();
        Assert.Null(Engine().RestoreOriginals().Problem);
        Assert.Empty(_windows.Values);
    }

    [Fact]
    public void Restoring_can_itself_be_undone()
    {
        var engine = Engine();
        engine.Change(Get("position"), Pick("position", 1));
        engine.RestoreOriginals();
        engine.UndoLast();
        Assert.Equal(1, _windows.Values[Get("position").Key]);
        Assert.True(engine.CanRestore);
    }

    [Fact]
    public void Unreadable_value_is_reported_and_never_overwritten()
    {
        _windows.Unreadable.Add(Get("position").Key);
        var engine = Engine();
        Assert.NotNull(engine.Read(Get("position")).Problem);
        Assert.NotNull(engine.Change(Get("position"), Pick("position", 1)).Problem);
        Assert.Empty(_windows.Values);
    }

    [Fact]
    public void Setup_comes_back_after_a_restart_as_one_undo_step()
    {
        var engine = Engine();
        engine.Change(Get("position"), Pick("position", 1));
        engine.Change(Get("alignment"), Pick("alignment", 0));
        engine.SaveSetup("Work");
        engine.RestoreOriginals();

        var later = Engine();
        Assert.Null(later.ApplySetup(Assert.Single(later.Setups)).Problem);
        Assert.Equal(1, _windows.Values[Get("position").Key]);
        Assert.Equal(0, _windows.Values[Get("alignment").Key]);
        later.UndoLast();
        Assert.Empty(_windows.Values);
    }

    [Fact]
    public void Setup_from_newer_Windows_skips_what_this_one_lacks()
    {
        var engine = Engine();
        engine.Change(Get("position"), Pick("position", 1));
        engine.Change(Get("alignment"), Pick("alignment", 0));
        engine.SaveSetup("Work");
        _windows.Values.Clear();

        var older = Engine(new(22631, 1));
        older.ApplySetup(older.Setups[0]);
        Assert.Equal(Get("alignment").Key, Assert.Single(_windows.Values).Key);
    }

    [Fact]
    public void Saving_under_the_same_name_replaces_the_setup()
    {
        var engine = Engine();
        engine.SaveSetup("Work");
        engine.Change(Get("position"), Pick("position", 1));
        engine.SaveSetup(" work ");
        Assert.Equal(1, Assert.Single(engine.Setups).Values["position"]);
        engine.DeleteSetup(engine.Setups[0]);
        Assert.Empty(Engine().Setups);
    }

    [Fact]
    public void Applying_a_setup_that_changes_nothing_adds_no_undo_step()
    {
        var engine = Engine();
        engine.SaveSetup("Same");
        engine.ApplySetup(engine.Setups[0]);
        Assert.False(engine.CanUndo);
        Assert.Empty(_windows.Announced);
    }
}

public class SettingsListTests
{
    private static bool Has(string id, int build, int revision) =>
        SettingsList.All.Single(s => s.Id == id).IsAvailable(new(build, revision));

    [Fact]
    public void Ids_are_unique() => Assert.Distinct(SettingsList.All.Select(s => s.Id));

    [Theory]
    [InlineData(19045, 1)]
    [InlineData(22631, 1)]
    [InlineData(26200, 9445)]
    public void No_two_rows_on_one_PC_change_the_same_value(int build, int revision) =>
        Assert.Distinct(SettingsList.All.Where(s => s.IsAvailable(new(build, revision))).Select(s => s.Key));

    [Fact]
    public void Every_default_is_one_of_the_choices() =>
        Assert.All(SettingsList.All, s => Assert.Contains(s.Choices, c => c.Value == s.Default));

    /// <summary>TaskbarDa is guarded by Windows' UCPD driver, and policies need administrator rights.</summary>
    [Fact]
    public void Protected_values_are_left_alone() =>
        Assert.DoesNotContain(SettingsList.All, s => s.Key.Name == "TaskbarDa" || s.Key.Path.Contains("Policies"));

    [Theory]
    [InlineData(19045, 6000, false)]
    [InlineData(22631, 6000, false)]
    [InlineData(26100, 9444, false)]
    [InlineData(26100, 9445, true)]
    [InlineData(26200, 9444, false)]
    [InlineData(26200, 9445, true)]
    [InlineData(26300, 1, true)]
    [InlineData(28000, 3085, false)]
    [InlineData(28000, 3086, true)]
    public void Position_needs_the_September_2026_update(int build, int revision, bool expected) =>
        Assert.Equal(expected, Has("position", build, revision));

    [Theory]
    [InlineData(19045, 1, true)]
    [InlineData(22000, 1, false)]
    public void Small_icons_are_for_Windows_10_only(int build, int revision, bool expected) =>
        Assert.Equal(expected, Has("small-icons-10", build, revision));

    [Theory]
    [InlineData(26100, 7170, false, true)]
    [InlineData(26100, 7171, true, false)]
    [InlineData(26200, 7170, false, true)]
    [InlineData(26200, 7171, true, false)]
    public void New_Start_menu_swaps_the_layout_choice(int build, int revision, bool view, bool layout)
    {
        Assert.Equal(view, Has("all-view", build, revision));
        Assert.Equal(layout, Has("start-layout", build, revision));
    }
}

public class RowTests
{
    [Fact]
    public void Refused_row_goes_back_and_says_why()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var windows = new FakeWindows();
        var engine = new SettingsEngine(windows, new SettingsStore(Path.Combine(folder, "s.json")), new(26200, 9445));
        var setting = SettingsList.All.Single(s => s.Id == "position");
        windows.Refused.Add(setting.Key);
        var model = new TaskbarModel(engine);
        var row = model.Rows.Single(r => r.Setting == setting);
        row.Selected = setting.Choices.Single(c => c.Value == 1);
        Assert.Equal("Bottom", row.Selected?.Label);
        Assert.NotNull(model.Message);
        Assert.True(model.IsProblem);
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Undo_updates_the_row_and_toggle()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var engine = new SettingsEngine(new FakeWindows(), new SettingsStore(Path.Combine(folder, "s.json")), new(26200, 9445));
        var model = new TaskbarModel(engine);
        var row = model.Rows.Single(r => r.Setting.Id == "user-info");
        Assert.True(row.IsOn);
        row.IsOn = false;
        Assert.True(model.CanUndo);
        model.Undo();
        Assert.True(row.IsOn);
        Assert.False(model.CanUndo);
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Preview_follows_the_settings()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var engine = new SettingsEngine(new FakeWindows(), new SettingsStore(Path.Combine(folder, "s.json")), new(26200, 9445));
        var model = new TaskbarModel(engine);
        Assert.Equal(new Preview(3, false, true, false, false, false, 100, 2, true, 0, true, true, true, true), model.Preview);
        model.Rows.Single(r => r.Setting.Id == "position").Selected = new("Left", 0);
        model.Rows.Single(r => r.Setting.Id == "recent").IsOn = false;
        Assert.Equal(0, model.Preview.Edge);
        Assert.False(model.Preview.Recent);
        Directory.Delete(folder, true);
    }

    [Theory]
    [InlineData(26200, 9445, new string[0])]
    [InlineData(26200, 9444, new[] { "position", "size", "start-size", "pinned", "recent", "all-apps", "user-info", "suggested-files" })]
    public void Missing_lists_only_what_a_newer_Windows_would_add(int build, int revision, string[] expected)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var model = new TaskbarModel(new(new FakeWindows(), new SettingsStore(Path.Combine(folder, "s.json")), new(build, revision)));
        Assert.Equal(expected, model.Missing.Select(s => s.Id));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Missing_leaves_out_a_choice_the_PC_has_in_another_form()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var model = new TaskbarModel(new(new FakeWindows(), new SettingsStore(Path.Combine(folder, "s.json")), new(19045, 1)));
        Assert.DoesNotContain(model.Missing, s => s.Name == "Search");
        Assert.Contains(model.Missing, s => s.Id == "alignment");
        Directory.Delete(folder, true);
    }
}
