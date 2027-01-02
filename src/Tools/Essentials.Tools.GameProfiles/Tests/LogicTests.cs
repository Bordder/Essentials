using System.Text.Json;
using Essentials.Core;
using Essentials.Tools.GameProfiles;

public class SwitcherTests
{
    private sealed class FakePart(string name, Func<GameProfile, object?> wish, List<string> said, bool fails = false) : IPart
    {
        public string Name => name;
        public object? Wish(GameProfile profile, Playing game) => wish(profile);
        public void Begin(Playing game, object value)
        {
            if (fails) throw new InvalidOperationException();
            said.Add($"{name} {value}");
        }
        public void End() => said.Add($"{name} back");
    }

    private readonly List<string> _said = [];
    private readonly List<string> _errors = [];

    private Switcher Make(bool overlayFails = false) => new(
    [
        new FakePart("overlay", p => p.ChangeOverlay ? p.OverlayOn : null, _said, overlayFails),
        new FakePart("clips", p => p.ChangeClips ? p.ClipSeconds : null, _said),
    ], (part, _) => _errors.Add(part));

    private static readonly Playing One = new("one", "One", "", 1), Two = new("two", "Two", "", 2);

    private string Said()
    {
        var text = string.Join("; ", _said);
        _said.Clear();
        return text;
    }

    [Fact]
    public void Changes_only_what_the_profile_says_and_puts_exactly_that_back()
    {
        var switcher = Make();
        var profile = new GameProfile { ChangeClips = true, ClipSeconds = 60 };
        switcher.Apply(One, profile);
        Assert.Equal("clips 60", Said());
        Assert.Equal(["clips"], switcher.Active);
        switcher.Apply(One, profile);
        Assert.Equal("", Said());
        switcher.Apply(null, null);
        Assert.Equal("clips back", Said());
        Assert.Null(switcher.Game);
    }

    [Fact]
    public void Editing_the_profile_during_the_game_touches_only_what_changed()
    {
        var switcher = Make();
        switcher.Apply(One, new GameProfile { ChangeClips = true, ClipSeconds = 60, ChangeOverlay = true });
        Said();
        switcher.Apply(One, new GameProfile { ChangeClips = true, ClipSeconds = 10, ChangeOverlay = true });
        Assert.Equal("clips 10", Said());
        switcher.Apply(One, new GameProfile { ChangeClips = true, ClipSeconds = 10 });
        Assert.Equal("overlay back", Said());
    }

    [Fact]
    public void Another_game_takes_over_without_going_back_in_between()
    {
        var switcher = Make();
        switcher.Apply(One, new GameProfile { ChangeClips = true, ClipSeconds = 60, ChangeOverlay = true });
        Said();
        switcher.Apply(Two, new GameProfile { ChangeClips = true, ClipSeconds = 60 });
        Assert.Equal("overlay back; clips 60", Said());
    }

    [Fact]
    public void One_part_that_fails_does_not_stop_the_others()
    {
        var switcher = Make(overlayFails: true);
        switcher.Apply(One, new GameProfile { ChangeClips = true, ClipSeconds = 60, ChangeOverlay = true });
        Assert.Equal("clips 60", Said());
        Assert.Equal(["overlay"], _errors);
    }

    [Fact]
    public void Volume_wishes_are_equal_when_their_levels_are()
    {
        static VolumesWish Wish(double v) => new([new AppLevel("a", "A", v, false)]);
        Assert.Equal(Wish(0.5), Wish(0.5));
        Assert.NotEqual(Wish(0.5), Wish(0.6));
    }
}

public class ProfileSettingsTests
{
    [Fact]
    public void Survives_saving()
    {
        var settings = new ProfileSettings { Profiles = [new() { Key = "steam:1", Name = "One", ChangeVolumes = true, Volumes = [new("a", "A", 0.4, true)] }] };
        var read = JsonSerializer.Deserialize<ProfileSettings>(JsonSerializer.Serialize(settings))!.Cleaned();
        Assert.Equal(new AppLevel("a", "A", 0.4, true), read.Profiles.Single().Volumes.Single());
        Assert.Equal("Volumes", read.Profiles.Single().Summary);
    }

    [Fact]
    public void Repairs_a_file_edited_by_hand()
    {
        var read = JsonSerializer.Deserialize<ProfileSettings>("""
            {"Profiles":[null,{"Key":""},{"Key":"a","Name":"","ClipSeconds":999999,"Volumes":null,"Arrangement":null},{"Key":"a"},{"Key":"b","Volumes":[null,{"App":"x","Name":"X","Volume":7}]}],"NotGames":null}
            """)!.Cleaned();
        Assert.Equal(["a", "b"], read.Profiles.Select(p => p.Key));
        Assert.Equal(1200, read.Profiles[0].ClipSeconds);
        Assert.Equal(1, read.Profiles[1].Volumes.Single().Volume);
        Assert.Empty(read.NotGames);
    }
}
