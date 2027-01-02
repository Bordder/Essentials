using Essentials.Core;

namespace Essentials.Tools.GameProfiles;

internal sealed class OverlayPart(IOverlayForGames overlay) : IPart
{
    public string Name => "overlay";
    public object? Wish(GameProfile profile, Playing game) => profile.ChangeOverlay ? new OverlayWish(profile.OverlayOn, profile.OverlayOn ? profile.OverlayLook : null) : null;
    public void Begin(Playing game, object wish) => overlay.Begin(game.Name, ((OverlayWish)wish).On, ((OverlayWish)wish).Look);
    public void End() => overlay.End();
}

internal sealed class VolumesPart(IVolumesForGames volumes) : IPart
{
    public string Name => "volumes";
    public object? Wish(GameProfile profile, Playing game) => !profile.ChangeVolumes || profile.Volumes.Count == 0 ? null
        : new VolumesWish([.. profile.Volumes.Select(v => v.App == GameProfile.TheGame ? v with { App = game.ExePath } : v)]);
    public void Begin(Playing game, object wish) => volumes.Begin(((VolumesWish)wish).Levels);
    public void End() => volumes.End();
}

internal sealed class ClipsPart(IClipsForGames clips) : IPart
{
    public string Name => "clips";
    public object? Wish(GameProfile profile, Playing game) => profile.ChangeClips ? new ClipsWish(profile.ClipSeconds, profile.TurnClippingOn) : null;
    public void Begin(Playing game, object wish) => clips.Begin(game.Name, ((ClipsWish)wish).Seconds, ((ClipsWish)wish).TurnOn);
    public void End() => clips.End();
}

internal sealed class WindowsPart(IWindowsForGames windows, Action<string?> said) : IPart
{
    public string Name => "windows";
    public object? Wish(GameProfile profile, Playing game) => profile.ChangeWindows && profile.Arrangement.Length > 0 ? new WindowsWish(profile.Arrangement) : null;
    public async void Begin(Playing game, object wish) => said(await windows.BeginAsync(((WindowsWish)wish).Arrangement, game.ProcessId));
    public async void End()
    {
        said(null);
        await windows.EndAsync();
    }
}
