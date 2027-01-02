using System.IO;
using System.Security;
using Essentials.Core;

namespace Essentials.Tools.Taskbar;

/// <summary>Where the values live. The tests use a dictionary in place of the registry.</summary>
public interface IWindowsSettings
{
    /// <summary>Null when the value is missing. Throws InvalidDataException when it is not a number.</summary>
    int? Read(SettingKey key);

    /// <summary>Null removes the value, which gives the choice back to Windows.</summary>
    void Write(SettingKey key, int? value);

    /// <summary>Tells the running taskbar and Start menu to look again.</summary>
    void Announce(IReadOnlyCollection<SettingKey> changed);
}

public sealed record Reading(int? Value, Choice? Selected, string? Problem);

/// <param name="Problem">Null when everything worked, otherwise a sentence for the person.</param>
public sealed record ChangeResult(int Changed, string? Problem);

public sealed class Setup
{
    public string Name { get; set; } = "";
    public Dictionary<string, int?> Values { get; set; } = [];
}

/// <summary>What the tool keeps on disk.</summary>
public sealed class TaskbarState
{
    /// <summary>Each changed setting as it was before Essentials first touched it. Null means there was no value.</summary>
    public Dictionary<string, int?> Originals { get; set; } = [];
    public List<Setup> Setups { get; set; } = [];
}

/// <summary>
/// Makes changes that can always be taken back. The value a setting had before the first change is on disk
/// before Windows is touched, so even a crash halfway leaves a way back.
/// </summary>
public sealed class SettingsEngine(IWindowsSettings windows, SettingsStore store, WindowsVersion version)
{
    private readonly TaskbarState _state = store.Load<TaskbarState>();
    private readonly Stack<Dictionary<Setting, int?>> _undo = new();

    public WindowsVersion Version => version;
    public IReadOnlyList<Setting> Available { get; } = [.. SettingsList.All.Where(s => s.IsAvailable(version))];
    public IReadOnlyList<Setting> Unavailable { get; } = [.. SettingsList.All.Where(s => !s.IsAvailable(version))];
    public IReadOnlyList<Setup> Setups => _state.Setups;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRestore => _state.Originals.Count > 0;

    public Reading Read(Setting setting)
    {
        if (TryRead(setting, out var value) is { } problem) return new(null, null, problem);
        return new(value, setting.Choices.FirstOrDefault(c => c.Value == (value ?? setting.Default)), null);
    }

    public ChangeResult Change(Setting setting, Choice choice) =>
        Apply(new() { [setting] = choice.Value }, remember: true);

    public ChangeResult UndoLast()
    {
        if (!_undo.TryPop(out var step)) return new(0, null);
        var result = Apply(step, remember: false);
        if (result.Problem is not null) _undo.Push(step);
        return result;
    }

    /// <summary>Puts back every setting as it was before Essentials first changed it.</summary>
    public ChangeResult RestoreOriginals() => Apply(FromIds(_state.Originals, SettingsList.All), remember: true);

    public ChangeResult ApplySetup(Setup setup) => Apply(FromIds(setup.Values, Available), remember: true);

    /// <summary>What Essentials changed, as it is now, for a backup.</summary>
    public Dictionary<string, int?> ChangedValues()
    {
        var values = new Dictionary<string, int?>();
        foreach (var setting in FromIds(_state.Originals, Available).Keys)
            values[setting.Id] = TryRead(setting, out var value) is { } problem ? throw new InvalidDataException(problem) : value;
        return values;
    }

    /// <summary>Makes exactly these changes. Anything else that Essentials changed goes back to how it was before.</summary>
    public ChangeResult ApplyChangedValues(Dictionary<string, int?> values)
    {
        var wanted = FromIds(_state.Originals, Available);
        foreach (var (setting, value) in FromIds(values, Available)) wanted[setting] = value;
        return Apply(wanted, remember: true);
    }

    /// <summary>Keeps every setting as it is now. A setup with the same name is replaced.</summary>
    public string? SaveSetup(string name)
    {
        name = name.Trim();
        var values = new Dictionary<string, int?>();
        foreach (var setting in Available)
            if (TryRead(setting, out var value) is null) values[setting.Id] = value;
        var index = _state.Setups.FindIndex(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var setup = new Setup { Name = name, Values = values };
        if (index < 0) _state.Setups.Add(setup);
        else _state.Setups[index] = setup;
        return Save();
    }

    public string? DeleteSetup(Setup setup)
    {
        _state.Setups.Remove(setup);
        return Save();
    }

    private static Dictionary<Setting, int?> FromIds(Dictionary<string, int?> values, IEnumerable<Setting> settings) =>
        settings.Where(s => values.ContainsKey(s.Id)).ToDictionary(s => s, s => values[s.Id]);

    private ChangeResult Apply(Dictionary<Setting, int?> wanted, bool remember)
    {
        var problems = new List<string>();
        var before = new Dictionary<Setting, int?>();
        foreach (var (setting, value) in wanted)
        {
            if (TryRead(setting, out var current) is { } problem) problems.Add(problem);
            else if (current != value) before[setting] = current;
        }

        foreach (var (setting, value) in before) _state.Originals.TryAdd(setting.Id, value);
        if (before.Count > 0 && Save() is { } saveProblem)
        {
            DropUnchangedOriginals(before.Keys);
            return new(0, saveProblem + " Nothing was changed.");
        }

        var changed = new Dictionary<Setting, int?>();
        foreach (var (setting, old) in before)
        {
            if (TryWrite(setting, wanted[setting]) is { } problem) problems.Add(problem);
            else changed[setting] = old;
        }

        DropUnchangedOriginals(before.Keys);
        if (before.Count > 0 && Save() is { } lateProblem) problems.Add(lateProblem);
        if (changed.Count > 0)
        {
            if (remember) _undo.Push(changed);
            windows.Announce([.. changed.Keys.Select(s => s.Key)]);
        }
        return new(changed.Count, problems.Count == 0 ? null : string.Join(' ', problems));
    }

    /// <summary>A setting that is back where it started needs no way back.</summary>
    private void DropUnchangedOriginals(IEnumerable<Setting> settings)
    {
        foreach (var setting in settings)
        {
            if (TryRead(setting, out var now) is null && _state.Originals.TryGetValue(setting.Id, out var original) && original == now)
                _state.Originals.Remove(setting.Id);
        }
    }

    private string? TryRead(Setting setting, out int? value)
    {
        value = null;
        try
        {
            value = windows.Read(setting.Key);
            return null;
        }
        catch (InvalidDataException) { return $"{setting.Name} holds something unexpected in Windows, so it was left alone."; }
        catch (Exception error) when (IsRefusal(error)) { return $"Windows would not let Essentials read {setting.Name}."; }
    }

    private string? TryWrite(Setting setting, int? value)
    {
        try
        {
            windows.Write(setting.Key, value);
            return windows.Read(setting.Key) == value ? null : $"Windows ignored the change to {setting.Name}.";
        }
        catch (Exception error) when (IsRefusal(error) || error is InvalidDataException)
        {
            return $"Windows refused the change to {setting.Name}.";
        }
    }

    private string? Save()
    {
        try
        {
            store.Save(_state);
            return null;
        }
        catch (Exception error) when (IsRefusal(error))
        {
            return $"Essentials could not save its own file: {error.Message}";
        }
    }

    private static bool IsRefusal(Exception error) => error is UnauthorizedAccessException or SecurityException or IOException;
}
