using System.Globalization;

namespace Essentials.Tools.WindowManager.Logic;

public enum WindowAction { Pin, Centre, NextZone, PreviousZone, Undo }

public sealed class SizePreset
{
    public const int MinLength = 100;
    public const int MaxLength = 16384;

    public string Name { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>The size leaves out the title bar and borders.</summary>
    public bool ContentOnly { get; set; }

    public string Shortcut { get; set; } = "";

    public static int? ParseLength(string text) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var length) && length is >= MinLength and <= MaxLength
            ? length : null;
}

public sealed class ZoneLayout
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public ZoneNode Root { get; set; } = new();
}

/// <summary>Everything the person has set up. Saved as JSON in the tool's own folder.</summary>
public sealed class WindowSettings
{
    public const int MaxGap = 40;
    public const string DefaultZoneKeys = "Ctrl+Alt+Shift";

    public static IReadOnlyDictionary<WindowAction, string> DefaultShortcuts { get; } = new Dictionary<WindowAction, string>
    {
        // Ctrl+Alt alone is the same as AltGr, which types characters such as the euro sign on many keyboards.
        [WindowAction.Pin] = "Ctrl+Alt+Shift+P",
        [WindowAction.Centre] = "Ctrl+Alt+Shift+C",
        [WindowAction.NextZone] = "Ctrl+Alt+Shift+Right",
        [WindowAction.PreviousZone] = "Ctrl+Alt+Shift+Left",
        [WindowAction.Undo] = "Ctrl+Alt+Shift+Z",
    };

    public List<SizePreset> Presets { get; set; } =
    [
        new() { Name = "Full HD", Width = 1920, Height = 1080 },
        new() { Name = "HD+", Width = 1600, Height = 900 },
        new() { Name = "HD", Width = 1280, Height = 720 },
        new() { Name = "HD video", Width = 1280, Height = 720, ContentOnly = true },
        new() { Name = "Classic 4:3", Width = 1024, Height = 768 },
        new() { Name = "Phone", Width = 480, Height = 900 },
    ];

    public List<ZoneLayout> Layouts { get; set; } = [];
    public string LayoutId { get; set; } = "";

    /// <summary>Screens with a layout of their own.</summary>
    public Dictionary<string, string> LayoutByScreen { get; set; } = [];

    public int Gap { get; set; }
    public bool DragWithShift { get; set; } = true;

    /// <summary>The keys held with 1 to 9 for the zones. Empty is off.</summary>
    public string ZoneKeys { get; set; } = DefaultZoneKeys;

    public Dictionary<WindowAction, string> Shortcuts { get; set; } = [];
    public List<Arrangement> Arrangements { get; set; } = [];

    public ZoneLayout LayoutFor(string screen) =>
        Layouts.Find(l => l.Id == LayoutByScreen.GetValueOrDefault(screen)) ?? Layouts.Find(l => l.Id == LayoutId) ?? Layouts[0];

    /// <summary>Uses a layout on one screen, or on every screen when there is no name.</summary>
    public void UseLayout(string? screen, ZoneLayout layout)
    {
        if (screen is not null) { LayoutByScreen[screen] = layout.Id; return; }
        LayoutId = layout.Id;
        LayoutByScreen.Clear();
    }

    public void RemoveLayout(ZoneLayout layout)
    {
        Layouts.Remove(layout);
        Repair();
    }

    /// <summary>Fills in what is missing and drops what makes no sense, so the rest of the tool need not check.</summary>
    public void Repair()
    {
        Presets ??= [];
        Layouts ??= [];
        LayoutByScreen ??= [];
        Shortcuts ??= [];
        Arrangements ??= [];
        ZoneKeys ??= "";
        Gap = Math.Clamp(Gap, 0, MaxGap);

        Presets.RemoveAll(p => p is null);
        foreach (var preset in Presets)
        {
            preset.Name ??= "";
            preset.Shortcut ??= "";
            preset.Width = Math.Clamp(preset.Width, SizePreset.MinLength, SizePreset.MaxLength);
            preset.Height = Math.Clamp(preset.Height, SizePreset.MinLength, SizePreset.MaxLength);
        }

        Layouts.RemoveAll(l => l?.Root is null || string.IsNullOrEmpty(l.Id));
        foreach (var layout in Layouts)
        {
            layout.Name ??= "";
            layout.Root.Repair();
        }
        if (Layouts.Count == 0) Layouts.AddRange(StarterLayouts());
        if (Layouts.All(l => l.Id != LayoutId)) LayoutId = Layouts[0].Id;
        foreach (var screen in LayoutByScreen.Where(p => Layouts.All(l => l.Id != p.Value)).Select(p => p.Key).ToArray())
            LayoutByScreen.Remove(screen);

        foreach (var (action, shortcut) in DefaultShortcuts) Shortcuts.TryAdd(action, shortcut);
        foreach (var action in Enum.GetValues<WindowAction>()) Shortcuts[action] ??= "";

        Arrangements.RemoveAll(a => a?.Windows is null);
        foreach (var arrangement in Arrangements)
        {
            arrangement.Name ??= "";
            arrangement.Windows.RemoveAll(w => w is null || w.Width <= 0 || w.Height <= 0);
        }
    }

    private static IEnumerable<ZoneLayout> StarterLayouts()
    {
        static ZoneNode Zone() => new();
        static ZoneNode Cut(SplitKind kind, double at, ZoneNode first, ZoneNode second) => new() { Split = kind, At = at, First = first, Second = second };
        const SplitKind columns = SplitKind.Columns, rows = SplitKind.Rows;

        yield return new() { Name = "Main and stack", Root = Cut(columns, 0.6, Zone(), Cut(rows, 0.5, Zone(), Zone())) };
        yield return new() { Name = "Halves", Root = Cut(columns, 0.5, Zone(), Zone()) };
        yield return new() { Name = "Thirds", Root = Cut(columns, 1 / 3d, Zone(), Cut(columns, 0.5, Zone(), Zone())) };
        yield return new() { Name = "Quarters", Root = Cut(columns, 0.5, Cut(rows, 0.5, Zone(), Zone()), Cut(rows, 0.5, Zone(), Zone())) };
        yield return new() { Name = "Wide middle", Root = Cut(columns, 0.25, Zone(), Cut(columns, 2 / 3d, Zone(), Zone())) };
        yield return new() { Name = "Top and bottom", Root = Cut(rows, 0.5, Zone(), Zone()) };
    }
}
