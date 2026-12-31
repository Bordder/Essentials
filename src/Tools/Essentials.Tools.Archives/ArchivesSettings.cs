using Essentials.Tools.Archives.Engine;

namespace Essentials.Tools.Archives;

/// <summary>Passwords are never saved.</summary>
public sealed class ArchivesSettings
{
    public Clash WhenExists { get; set; } = Clash.KeepBoth;
    public bool TidyFolder { get; set; } = true;
    public bool ShowWhenDone { get; set; } = true;
    public ArchiveKind Kind { get; set; } = ArchiveKind.Zip;
    public Strength Strength { get; set; } = Strength.Normal;
    public List<string> Recent { get; set; } = [];
}
