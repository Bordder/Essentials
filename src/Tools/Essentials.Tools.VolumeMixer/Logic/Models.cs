namespace Essentials.Tools.VolumeMixer;

/// <summary>An output device. Volume and peak run from 0 to 1.</summary>
public sealed record DeviceReading(string Id, string Name, bool IsDefault, float Volume, bool Muted, float Peak);

/// <summary>Where an app's name and icon come from. PackageId is set for Microsoft Store apps.</summary>
public sealed record AppIdentity(string Key, string FallbackName, string? Path = null, string? PackageId = null)
{
    public static readonly AppIdentity SystemSounds = new("system-sounds", "System sounds");
}

/// <summary>One sound stream. An app often has several, for example one per browser process.</summary>
public sealed record SessionReading(AppIdentity App, uint ProcessId, float Volume, bool Muted, float Peak, bool Playing);

/// <summary>All streams of one app together. DeviceId is null when the app follows the Windows default.</summary>
public sealed record AppReading(
    AppIdentity App, IReadOnlyList<uint> ProcessIds, float Volume, bool Muted, float Peak, string? DeviceId);

/// <summary>Everything the page shows. AppsUnreadable tells "could not look" apart from "nothing is playing".</summary>
public sealed record Snapshot(IReadOnlyList<DeviceReading> Devices, IReadOnlyList<AppReading> Apps, bool CanRouteApps,
    bool AppsUnreadable = false, string? Problem = null)
{
    public static Snapshot Failed(string problem) => new([], [], false, Problem: problem);
}

/// <summary>A failure with a message that is written for the person.</summary>
public sealed class AudioException(string message, Exception? inner = null) : Exception(message, inner);
