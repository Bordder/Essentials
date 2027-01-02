using Essentials.Games;

public class GameRulesTests
{
    private static readonly InstalledGame[] Installed =
    [
        new("steam:1", "Speed Racer", @"D:\Steam\steamapps\common\Speed"),
        new("steam:2", "Speed Racer 2", @"D:\Steam\steamapps\common\Speed 2"),
        new("steam:3", "Blender", @"D:\Steam\steamapps\common\Blender"),
    ];

    private static GameRules Rules(ChosenGame[]? chosen = null, string[]? ignored = null, string[]? windows = null) =>
        new(Installed, new HashSet<string>(windows ?? [], StringComparer.OrdinalIgnoreCase), chosen ?? [], ignored ?? []);

    [Theory]
    [InlineData(@"d:\steam\steamapps\common\Speed\bin\speed.exe", "steam:1")]
    [InlineData(@"D:\Steam\steamapps\common\Speed 2\speed2.exe", "steam:2")]
    [InlineData(@"D:\Steam\steamapps\common\Speed\SpeedLauncher.exe", null)]
    [InlineData(@"D:\Steam\steamapps\common\Speed\UnityCrashHandler64.exe", null)]
    [InlineData(@"D:\Steam\steamapps\common\Blender\blender.exe", null)]
    [InlineData(@"C:\XboxGames\Forza Horizon 5\Content\ForzaHorizon5.exe", "folder:forza horizon 5")]
    [InlineData(@"C:\Riot Games\League of Legends\Game\League of Legends.exe", "folder:league of legends")]
    [InlineData(@"C:\Riot Games\Riot Client\RiotClientServices.exe", null)]
    [InlineData(@"C:\Users\me\AppData\Local\Roblox\Versions\version-1\RobloxPlayerBeta.exe", "exe:robloxplayerbeta")]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", null)]
    public void Knows_games_by_their_folder(string path, string? key) => Assert.Equal(key, Rules().Identify(path)?.Key);

    [Fact]
    public void A_game_Windows_knows_counts()
    {
        Assert.Equal(new GameMatch("exe:mine", "mine"), Rules(windows: [@"C:\Mine\mine.exe"]).Identify(@"c:\mine\MINE.exe") is { } m ? m with { Name = m.Name.ToLowerInvariant() } : null);
    }

    [Fact]
    public void A_chosen_program_is_still_known_after_an_update_moved_it()
    {
        var rules = Rules(chosen: [new("exe:paint", "Paint game", @"C:\v1\paint.exe")]);
        Assert.Equal("Paint game", rules.Identify(@"C:\v2\Paint.exe")?.Name);
    }

    [Fact]
    public void Common_file_names_are_told_apart_by_folder()
    {
        var rules = Rules(chosen: [new(Rules().KeyOf(@"C:\One\game.exe"), "One", @"C:\One\game.exe")]);
        Assert.NotNull(rules.Identify(@"E:\One\game.exe"));
        Assert.Null(rules.Identify(@"C:\Two\game.exe"));
    }

    [Fact]
    public void Ignored_games_stay_out_and_choosing_one_beats_every_guess()
    {
        Assert.Null(Rules(ignored: ["steam:1"]).Identify(@"D:\Steam\steamapps\common\Speed\speed.exe"));
        var launcher = @"D:\Steam\steamapps\common\Speed\SpeedLauncher.exe";
        Assert.Equal("steam:1", Rules(chosen: [new("steam:1", "Speed", launcher)]).Identify(launcher)?.Key);
    }
}

public class GameTrackerTests
{
    private static readonly DateTime Start = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    private readonly GameTracker _tracker = new();
    private readonly HashSet<(int, DateTime)> _alive = [];
    private readonly HashSet<string> _notGames = [];

    private (int Quit, int Started) Look(double second, params (int Id, bool Big)[] windows)
    {
        var seen = windows.Select(w => new SeenProcess(w.Id, Start, w.Big)).ToArray();
        var (quit, started) = _tracker.Look(Start.AddSeconds(second), seen, (id, at) => _alive.Contains((id, at)),
            p => _notGames.Contains("g" + p.ProcessId / 10) ? null : new RunningGame(p.ProcessId, "", "", p.StartedAt, "g" + p.ProcessId / 10));
        return (quit.Count, started.Count);
    }

    [Fact]
    public void Starts_with_a_big_window_and_quits_with_the_process()
    {
        _alive.Add((10, Start));
        Assert.Equal((0, 0), Look(0, (10, false)));
        Assert.Equal((0, 1), Look(2, (10, true)));
        Assert.Equal((0, 0), Look(4, (10, false))); // minimised
        _alive.Clear();
        Assert.Equal((1, 0), Look(6));
        Assert.Empty(_tracker.Running);
    }

    [Fact]
    public void Losing_the_window_for_a_moment_is_not_quitting_but_staying_in_the_background_is()
    {
        _alive.Add((10, Start));
        Look(0, (10, true));
        Assert.Equal((0, 0), Look(10));
        Assert.Equal((0, 0), Look(12, (10, true)));
        Assert.Equal((0, 0), Look(30));
        Assert.Equal((1, 0), Look(33));
        Assert.Equal((0, 1), Look(60, (10, true)));
    }

    [Fact]
    public void A_process_id_that_Windows_uses_again_is_another_program()
    {
        _alive.Add((10, Start));
        Look(0, (10, true));
        _alive.Clear();
        _alive.Add((10, Start.AddSeconds(5)));
        Assert.Equal((1, 0), Look(6));
    }

    [Fact]
    public void Two_programs_of_one_game_count_once_and_two_games_are_listed_newest_first()
    {
        foreach (var id in (int[])[10, 11, 20]) _alive.Add((id, Start));
        Assert.Equal((0, 1), Look(0, (10, true), (11, true)));
        Assert.Equal((0, 1), Look(2, (10, true), (11, true), (20, true)));
        Assert.Equal([20, 10], _tracker.Running.Select(g => g.ProcessId));
    }

    [Fact]
    public void Saying_that_it_is_not_a_game_ends_it()
    {
        _alive.Add((10, Start));
        Look(0, (10, true));
        _notGames.Add("g1");
        Assert.Equal((1, 0), Look(2, (10, true)));
    }
}
