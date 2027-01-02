namespace Essentials.Tools.ClipboardHistory;

public sealed class ClipboardSettings
{
    /// <summary>Off until the person turns it on, because it keeps what they copy.</summary>
    public bool On { get; set; }

    public string Shortcut { get; set; } = "Ctrl+Alt+V";

    /// <summary>Press Ctrl+V for the person after they pick something.</summary>
    public bool PasteAfterPick { get; set; } = true;

    public bool KeepAfterRestart { get; set; } = true;
    public bool SavePictures { get; set; } = true;

    /// <summary>0 keeps everything until the history is full.</summary>
    public int KeepDays { get; set; } = 30;

    /// <summary>Process names of apps whose copies are never saved, on top of <see cref="CopyRules.PasswordApps"/>.</summary>
    public List<string> IgnoredApps { get; set; } = [];
}
