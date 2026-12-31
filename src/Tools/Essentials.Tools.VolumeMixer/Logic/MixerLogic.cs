namespace Essentials.Tools.VolumeMixer;

/// <summary>The decisions the mixer makes, kept apart from Windows so they can be tested anywhere.</summary>
public static class MixerLogic
{
    private const string DevicePrefix = @"\\?\SWD#MMDEVAPI#";
    private const string OutputSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    /// <summary>One entry per app, by name, with System sounds last.</summary>
    public static IReadOnlyList<AppReading> Group(
        IEnumerable<SessionReading> sessions, Func<IReadOnlyList<uint>, string?> deviceOf) =>
        [.. sessions
            .GroupBy(s => s.App.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                // A stream that is playing says more about how loud the app is than an idle leftover does.
                var relevant = group.Any(s => s.Playing) ? group.Where(s => s.Playing).ToArray() : [.. group];
                var ids = group.Select(s => s.ProcessId).Where(id => id != 0).Distinct().ToArray();
                return new AppReading(group.First().App, ids, relevant.Max(s => s.Volume), relevant.All(s => s.Muted),
                    group.Max(s => s.Peak), ids.Length == 0 ? null : deviceOf(ids));
            })
            .OrderBy(a => a.App.Key == AppIdentity.SystemSounds.Key)
            .ThenBy(a => a.App.FallbackName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(a => a.App.Key, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The device after the current one, or null when there is nothing to switch to.</summary>
    public static DeviceReading? NextDevice(IReadOnlyList<DeviceReading> devices, IReadOnlyCollection<string> skipped)
    {
        var current = devices.ToList().FindIndex(d => d.IsDefault);
        for (var step = 1; step <= devices.Count; step++)
        {
            var device = devices[(current + step) % devices.Count];
            if (!device.IsDefault && !skipped.Contains(device.Id)) return device;
        }
        return null;
    }

    /// <summary>The app a process belongs to: that exact process first, then the same program.</summary>
    public static AppReading? FindApp(IReadOnlyList<AppReading> apps, uint processId, string? key) =>
        apps.FirstOrDefault(a => a.ProcessIds.Contains(processId))
        ?? apps.FirstOrDefault(a => string.Equals(a.App.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Moves to the next multiple of the step, so 47 goes up to 50 and not 57.</summary>
    public static float Step(float volume, int steps, int percent = 10)
    {
        var now = (int)Math.Round(volume * 100);
        var target = steps > 0 ? (now / percent + steps) * percent : ((now + percent - 1) / percent + steps) * percent;
        return Math.Clamp(target, 0, 100) / 100f;
    }

    /// <summary>Windows stores an app's device as a device path instead of the plain endpoint id.</summary>
    public static string ToDevicePath(string endpointId) => DevicePrefix + endpointId + OutputSuffix;

    public static string? FromDevicePath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (path.StartsWith(DevicePrefix, StringComparison.OrdinalIgnoreCase)) path = path[DevicePrefix.Length..];
        if (path.EndsWith(OutputSuffix, StringComparison.OrdinalIgnoreCase)) path = path[..^OutputSuffix.Length];
        return path;
    }
}
