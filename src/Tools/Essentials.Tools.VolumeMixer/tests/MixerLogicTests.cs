using Essentials.Core;
using Essentials.Tools.VolumeMixer;

public class MixerLogicTests
{
    private static DeviceReading Device(string id, bool isDefault = false) => new(id, id, isDefault, 1, false, 0);

    private static SessionReading Session(string app, uint process, float volume = 1, bool muted = false, float peak = 0, bool playing = true) =>
        new(new AppIdentity(app, app), process, volume, muted, peak, playing);

    [Fact]
    public void Processes_of_one_program_become_one_app()
    {
        var apps = MixerLogic.Group([Session(@"C:\Chrome.exe", 1, peak: 0.2f), Session(@"c:\chrome.exe", 2, peak: 0.7f), Session("b", 3)], _ => null);

        Assert.Equal(2, apps.Count);
        var chrome = apps.Single(a => a.ProcessIds.Count == 2);
        Assert.Equal([1u, 2u], chrome.ProcessIds);
        Assert.Equal(0.7f, chrome.Peak);
    }

    [Fact]
    public void An_idle_leftover_does_not_decide_the_volume()
    {
        var app = MixerLogic.Group([Session("a", 1, 0.3f, muted: true), Session("a", 2, 1f, playing: false)], _ => null).Single();
        Assert.Equal(0.3f, app.Volume);
        Assert.True(app.Muted);
    }

    [Fact]
    public void An_app_is_muted_only_when_all_of_it_is() =>
        Assert.False(MixerLogic.Group([Session("a", 1, muted: true), Session("a", 2)], _ => null).Single().Muted);

    [Fact]
    public void System_sounds_come_last_and_have_no_device()
    {
        var system = new SessionReading(AppIdentity.SystemSounds, 0, 1, false, 0, false);
        var apps = MixerLogic.Group([system, system, Session("zoom", 1), Session("Audacity", 2)], _ => "headset");
        Assert.Equal(["Audacity", "zoom", "System sounds"], apps.Select(a => a.App.FallbackName));
        Assert.Null(apps[^1].DeviceId);
        Assert.Equal("headset", apps[0].DeviceId);
    }

    [Theory]
    [InlineData("a", "", "b")]
    [InlineData("c", "", "a")]
    [InlineData("a", "b", "c")]
    [InlineData("a", "b,c", null)]
    [InlineData("b", "b", "c")] // The current device may itself be skipped.
    [InlineData("none", "", "a")]
    public void Next_device_wraps_and_skips(string current, string skipped, string? expected)
    {
        var devices = new[] { "a", "b", "c" }.Select(id => Device(id, id == current)).ToArray();
        Assert.Equal(expected, MixerLogic.NextDevice(devices, skipped.Split(','))?.Id);
    }

    [Fact]
    public void One_or_no_device_gives_nothing_to_switch_to()
    {
        Assert.Null(MixerLogic.NextDevice([], []));
        Assert.Null(MixerLogic.NextDevice([Device("a", true)], []));
    }

    [Theory]
    [InlineData(0.50f, 1, 0.60f)]
    [InlineData(0.47f, 1, 0.50f)]
    [InlineData(0.47f, -1, 0.40f)]
    [InlineData(0.50f, -1, 0.40f)]
    [InlineData(0.05f, -1, 0f)]
    [InlineData(1f, 1, 1f)]
    [InlineData(0f, -1, 0f)]
    public void Steps_land_on_round_numbers(float from, int steps, float expected) =>
        Assert.Equal(expected, MixerLogic.Step(from, steps), 3);

    [Fact]
    public void Device_paths_survive_the_round_trip()
    {
        const string id = "{0.0.0.00000000}.{3a5bd8c5-1f4c-4c5b-9a51-0c6b4b1f8a11}";
        var path = MixerLogic.ToDevicePath(id);
        Assert.Equal(@"\\?\SWD#MMDEVAPI#" + id + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}", path);
        Assert.Equal(id, MixerLogic.FromDevicePath(path));
        Assert.Null(MixerLogic.FromDevicePath(""));
    }

    [Fact]
    public void The_app_in_front_is_found_by_process_then_by_program()
    {
        var apps = MixerLogic.Group([Session("game", 10), Session("discord", 20)], _ => null);
        Assert.Equal("discord", MixerLogic.FindApp(apps, 20, null)?.App.Key);
        Assert.Equal("discord", MixerLogic.FindApp(apps, 99, "DISCORD")?.App.Key);
        Assert.Null(MixerLogic.FindApp(apps, 99, "notepad"));
        Assert.Null(MixerLogic.FindApp(apps, 0, null));
    }

    [Fact]
    public void Default_shortcuts_are_valid_and_different()
    {
        var settings = new MixerSettings();
        string[] all = [settings.NextDevice, settings.AppUp, settings.AppDown, settings.AppMute];
        Assert.All(all, text => Assert.True(Hotkey.TryParse(text, out _)));
        Assert.Equal(all.Length, all.Distinct().Count());
    }
}
