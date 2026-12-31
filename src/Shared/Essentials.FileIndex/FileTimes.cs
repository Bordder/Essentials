namespace Essentials.FileIndex;

/// <summary>Modified times as whole seconds since 1970 UTC, which fit in four bytes until 2106. 0 means unknown.</summary>
public static class FileTimes
{
    private const long SecondsFrom1601To1970 = 11_644_473_600;

    public static uint ToSeconds(DateTime time) => Clamp((time.ToUniversalTime() - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerSecond);

    /// <summary>From the 100-nanosecond count that Windows and NTFS store.</summary>
    public static uint FromFileTime(long fileTime) => Clamp(fileTime / TimeSpan.TicksPerSecond - SecondsFrom1601To1970);

    public static DateTime? ToLocal(uint seconds) => seconds == 0 ? null : DateTime.UnixEpoch.AddSeconds(seconds).ToLocalTime();

    private static uint Clamp(long seconds) => (uint)Math.Clamp(seconds, 0, uint.MaxValue);
}
