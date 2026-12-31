namespace Essentials.Tools.VolumeMixer.Audio;

/// <summary>The sound system. Used from the audio thread only. Failures the person can act on are AudioExceptions.</summary>
public interface IAudio : IDisposable
{
    /// <summary>Looks for new and closed devices and apps.</summary>
    void Refresh();

    /// <summary>Current levels of what the last Refresh found. Cheap enough to call many times a second.</summary>
    Snapshot Read();

    void SetDeviceVolume(string deviceId, float volume);
    void SetDeviceMuted(string deviceId, bool muted);
    void MakeDefault(string deviceId);
    void SetAppVolume(string appKey, float volume);
    void SetAppMuted(string appKey, bool muted);
    void SetAppDevice(string appKey, string? deviceId);

    AppIdentity Identify(uint processId);
}
