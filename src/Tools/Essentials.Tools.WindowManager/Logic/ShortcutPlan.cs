using Essentials.Core;

namespace Essentials.Tools.WindowManager.Logic;

/// <summary>One shortcut and what it does: an action, a zone (from 0) or a preset.</summary>
public sealed record PlannedShortcut(Hotkey Hotkey, string Name, WindowAction? Action = null, int? Zone = null, SizePreset? Preset = null);

public static class ShortcutPlan
{
    public static string NameOf(WindowAction action) => action switch
    {
        WindowAction.Pin => "Pin or unpin",
        WindowAction.Centre => "Centre on its screen",
        WindowAction.NextZone => "Move to the next zone",
        WindowAction.PreviousZone => "Move to the previous zone",
        _ => "Undo the last move",
    };

    public static IReadOnlyList<PlannedShortcut> For(WindowSettings settings)
    {
        var plan = new List<PlannedShortcut>();
        foreach (var action in Enum.GetValues<WindowAction>())
            if (Hotkey.TryParse(settings.Shortcuts.GetValueOrDefault(action), out var key))
                plan.Add(new(key, NameOf(action), Action: action));
        for (var zone = 0; zone < ZoneNode.MaxZones; zone++)
            if (Hotkey.TryParse($"{settings.ZoneKeys}+{zone + 1}", out var key))
                plan.Add(new(key, $"Zone {zone + 1}", Zone: zone));
        foreach (var preset in settings.Presets)
            if (Hotkey.TryParse(preset.Shortcut, out var key))
                plan.Add(new(key, preset.Name, Preset: preset));
        return plan;
    }

    /// <summary>What already uses a shortcut in this tool, or null. Except is the action or preset being changed.</summary>
    public static string? UsedBy(WindowSettings settings, string shortcut, object? except) =>
        Hotkey.TryParse(shortcut, out var key)
            ? For(settings).FirstOrDefault(s => s.Hotkey == key && !(except is not null && (ReferenceEquals(s.Preset, except) || Equals(s.Action, except))))?.Name
            : null;
}
