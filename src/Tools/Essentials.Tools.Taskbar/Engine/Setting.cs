namespace Essentials.Tools.Taskbar;

public enum Page { Taskbar, Start }

/// <summary>One number that Windows keeps, normally a DWORD under HKEY_CURRENT_USER.</summary>
public sealed record SettingKey(string Path, string Name)
{
    /// <summary>Auto-hide is set with a documented Windows call, not in the registry.</summary>
    public static readonly SettingKey AutoHide = new("shell", "AutoHide");

    /// <summary>Our own value. The taskbar's see-through level lasts only while Essentials runs, see TaskbarFader.</summary>
    public static readonly SettingKey Fade = new(@"Software\Essentials", "TaskbarOpacity");
}

public sealed record Choice(string Label, int Value);

/// <param name="Default">What Windows does when the value is missing.</param>
/// <param name="Needs">Says which Windows has it, for people whose Windows does not.</param>
public sealed record Setting(
    string Id, Page Page, string Group, string Name, string Help, SettingKey Key, Choice[] Choices, int Default,
    Func<WindowsVersion, bool> IsAvailable, string Needs)
{
    public bool IsToggle => Choices is [{ Label: "On" }, { Label: "Off" }];
}

public sealed record WindowsVersion(int Build, int Revision)
{
    public bool Is11 => Build >= 22000;

    /// <summary>True when the PC has this update. 24H2 and 25H2 (26100 and 26200) share their updates and revision numbers.</summary>
    public bool Has24H2Update(int revision) => Build > 26200 || Build is 26100 or 26200 && Revision >= revision;

    /// <summary>The update that brought back the movable taskbar and the Start menu sections.</summary>
    public bool HasSeptember2026 => Build == 28000 ? Revision >= 3086 : Has24H2Update(9445);
}
