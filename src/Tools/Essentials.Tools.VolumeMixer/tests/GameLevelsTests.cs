using Essentials.Core;
using Essentials.Tools.VolumeMixer;

public class GameLevelsTests
{
    private const string Game = @"C:\Games\game.exe", Music = @"C:\Apps\music.exe";

    private static AppReading App(string key, float volume, bool muted = false) => new(new AppIdentity(key, key), [1], volume, muted, 0, null);
    private static AppLevel Level(string key, double volume, bool muted = false) => new(key, key, volume, muted);

    [Fact]
    public void Sets_an_app_once_and_puts_it_back()
    {
        var levels = new GameLevels([]);
        levels.Begin([Level(Music, 0.2)]);
        Assert.Equal([Level(Music, 0.2)], levels.Look([App(Music, 0.75f), App("other", 1)]));
        Assert.Empty(levels.Look([App(Music, 0.5f)])); // moved by hand, so left alone
        levels.End();
        Assert.Equal([Level(Music, 0.75)], levels.Look([App(Music, 0.5f)]));
        Assert.Empty(levels.Owed);
    }

    [Fact]
    public void Waits_for_an_app_that_has_no_sound_yet()
    {
        var levels = new GameLevels([]);
        levels.Begin([Level(Game, 0.5)]);
        Assert.Empty(levels.Look([]));
        Assert.True(levels.IsWaiting);
        Assert.Single(levels.Look([App(Game, 1)]));
        Assert.False(levels.IsWaiting);
    }

    [Fact]
    public void The_game_gets_its_volume_back_the_next_time_it_plays_sound()
    {
        var levels = new GameLevels([]);
        levels.Begin([Level(Game, 0.5)]);
        levels.Look([App(Game, 1)]);
        levels.End();
        Assert.Empty(levels.Look([])); // it has quit
        var afterRestart = new GameLevels(levels.Owed);
        Assert.Equal([Level(Game, 1)], afterRestart.Look([App(Game, 0.5f)]));
    }

    [Fact]
    public void Playing_twice_does_not_forget_the_first_volume()
    {
        var levels = new GameLevels([]);
        for (var i = 0; i < 2; i++)
        {
            levels.Begin([Level(Game, 0.5)]);
            levels.Look([App(Game, i == 0 ? 1 : 0.5f)]);
            levels.End();
            levels.Look([]);
        }
        Assert.Equal([Level(Game, 1)], levels.Look([App(Game, 0.5f)]));
    }

    [Fact]
    public void Knows_an_app_that_an_update_moved_to_another_folder()
    {
        Assert.True(GameLevels.Same(@"C:\Discord\app-1.0\Discord.exe", @"C:\Discord\app-1.1\discord.exe"));
        Assert.False(GameLevels.Same("system-sounds", @"C:\system-sounds"));
    }

    [Fact]
    public void Changing_the_profile_puts_back_the_apps_that_are_no_longer_in_it()
    {
        var levels = new GameLevels([]);
        levels.Begin([Level(Music, 0.2), Level(Game, 0.5)]);
        levels.Look([App(Music, 1), App(Game, 1)]);
        levels.Begin([Level(Game, 0.6)]);
        Assert.Equal([Level(Music, 1), Level(Game, 0.6)], levels.Look([App(Music, 0.2f), App(Game, 0.5f)]));
    }
}
