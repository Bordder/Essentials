namespace Essentials.Telemetry;

/// <param name="Process">The process name without .exe.</param>
/// <param name="OnlyWithGame">False for parts that run from Windows start-up even when no game does.</param>
public sealed record AntiCheatInfo(string Name, string Process, bool OnlyWithGame = true);

/// <summary>
/// Recognises anti-cheats by the names of running processes, which any program may list. It is used only to switch our
/// own features off. It cannot see anti-cheats without a process of their own, such as VAC and Ricochet.
/// </summary>
public static class AntiCheat
{
    public static IReadOnlyList<AntiCheatInfo> Known { get; } =
    [
        new("Riot Vanguard", "vgc"),
        new("Riot Vanguard", "vgtray", OnlyWithGame: false),
        new("FACEIT Anti-Cheat", "faceitservice"),
        new("FACEIT Anti-Cheat", "faceit-ac"),
        new("Easy Anti-Cheat", "EasyAntiCheat"),
        new("Easy Anti-Cheat", "EasyAntiCheat_EOS"),
        new("BattlEye", "BEService"),
        new("BattlEye", "BEService_x64"),
        new("EA Javelin", "EAAntiCheat.GameService"),
        new("Tencent ACE", "SGuard64"),
        new("Tencent ACE", "SGuardSvc64"),
        new("nProtect GameGuard", "GameMon.des"),
        new("nProtect GameGuard", "GameMon64.des"),
        new("PunkBuster", "PnkBstrA", OnlyWithGame: false),
        new("ESEA", "ESEAClient"),
    ];

    public static AntiCheatInfo? Find(IEnumerable<string> processNames, bool forDriver)
    {
        var running = processNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Known.FirstOrDefault(known => (forDriver || known.OnlyWithGame) && running.Contains(known.Process));
    }
}
