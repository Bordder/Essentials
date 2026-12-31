namespace Essentials.Tools.AppLauncher;

public enum ItemKind { App, Game, Custom, Setting, Command, File, Web, Answer }

public enum SearchEngine { Google, Bing, DuckDuckGo, Off }

/// <summary>One thing the launcher can open. Target is a path, a shell address, a link or a command name.</summary>
public sealed record LaunchItem(string Id, string Name, string Detail, ItemKind Kind, string Target)
{
    public string Arguments { get; init; } = "";

    /// <summary>Extra words that find the item but are not shown.</summary>
    public string Keywords { get; init; } = "";

    /// <summary>A picture or program to take the icon from, when Target has no icon of its own.</summary>
    public string? IconPath { get; init; }

    /// <summary>The file or folder "Open file location" shows. Null when there is none.</summary>
    public string? Location { get; init; }

    public bool NeedsConfirming { get; init; }

    /// <summary>Only programs can run as administrator. Links to documents, games and settings cannot.</summary>
    public bool CanRunAsAdmin => Kind is ItemKind.App or ItemKind.Custom && Address.Scheme(Target) is null or "shell";

    /// <summary>Answers and typed addresses are made on the spot, so they cannot be pinned or hidden.</summary>
    public bool IsLasting => Kind is not (ItemKind.File or ItemKind.Web or ItemKind.Answer);
}

/// <summary>One row of results. Positions are the letters of the name to make bold.</summary>
public sealed record SearchResult(LaunchItem Item, IReadOnlyList<int> Positions, double Score);

public sealed class CustomShortcut
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";

    public LaunchItem ToItem() =>
        new($"custom:{Name}|{Target}|{Arguments}", Name, "Your shortcut", ItemKind.Custom, Target)
        {
            Arguments = Arguments,
            Location = Address.Scheme(Target) is null ? Target : null,
        };
}

public sealed class HiddenItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class LauncherSettings
{
    /// <summary>Null until the person picks one. The launcher then uses the first default that is free.</summary>
    public string? Shortcut { get; set; }
    public bool PauseInFullscreen { get; set; } = true;
    public bool ShowWindowsSettings { get; set; } = true;
    public SearchEngine WebSearch { get; set; } = SearchEngine.Google;
    public List<string> Folders { get; set; } = [];
    public List<CustomShortcut> Custom { get; set; } = [];
    public List<string> Pinned { get; set; } = [];
    public List<HiddenItem> Hidden { get; set; } = [];
}
