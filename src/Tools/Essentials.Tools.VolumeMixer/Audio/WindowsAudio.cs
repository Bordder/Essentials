using Essentials.Core;
using System.Runtime.InteropServices;
using Essentials.Tools.VolumeMixer.Apps;

namespace Essentials.Tools.VolumeMixer.Audio;

internal sealed class WindowsAudio : IAudio
{
    private const int ActiveDevices = 1;
    private const int AllContexts = 0x17;
    private static readonly Guid Context = new("5d0e6a53-3f0c-4c62-9f4e-6b2d1f7a9c11");

    private readonly IMMDeviceEnumerator _enumerator = ComObjects.Create<IMMDeviceEnumerator>(new("BCDE0395-E52F-467C-8E3D-C4579291692E"));
    private readonly AppIdentities _identities = new();
    private readonly AppRouting? _routing;
    private readonly Action<string, Exception?> _log;
    private readonly Dictionary<string, string?> _routes = new(StringComparer.OrdinalIgnoreCase);
    private List<Device> _devices = [];
    private bool _appsUnreadable;

    public WindowsAudio(Action<string, Exception?> log)
    {
        _log = log;
        _routing = AppRouting.TryCreate(log);
    }

    public void Refresh()
    {
        var found = new List<Device>();
        _appsUnreadable = false;
        try
        {
            var defaultId = DefaultId(DeviceRole.Multimedia);
            Marshal.ThrowExceptionForHR(_enumerator.EnumAudioEndpoints(DataFlow.Render, ActiveDevices, out var collection));
            try
            {
                collection.GetCount(out var count);
                for (var i = 0; i < count; i++)
                {
                    // A device can vanish between being listed and being opened. The others still work.
                    try { found.Add(Open(collection, i, defaultId)); }
                    catch (Exception error) when (IsComFailure(error)) { _log("Could not open an output device", error); }
                }
            }
            finally { Release(collection); }
        }
        catch
        {
            foreach (var device in found) device.Dispose();
            throw;
        }

        foreach (var device in _devices) device.Dispose();
        _devices = [.. found.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Id)];
        _identities.KeepOnly(Sessions.Select(s => s.ProcessId));
        _routes.Clear();
    }

    public Snapshot Read()
    {
        var sessions = new List<SessionReading>();
        foreach (var session in Sessions)
            if (Try(session.Read) is { } reading) sessions.Add(reading);
        var devices = _devices.Select(d => Try(d.Read)).OfType<DeviceReading>().ToArray();
        return new Snapshot(devices, MixerLogic.Group(sessions, RouteOf), _routing is not null, _appsUnreadable);
    }

    public void SetDeviceVolume(string deviceId, float volume) =>
        Find(deviceId).Volume.SetMasterVolumeLevelScalar(Math.Clamp(volume, 0, 1), Context);

    public void SetDeviceMuted(string deviceId, bool muted) => Find(deviceId).Volume.SetMute(muted, Context);

    public void MakeDefault(string deviceId)
    {
        // Voice calls can have their own device. Take them along only when they were on the same one.
        var calls = DefaultId(DeviceRole.Communications);
        DefaultDevice.Set(deviceId, includeCalls: calls is null || calls == DefaultId(DeviceRole.Multimedia));
    }

    public void SetAppVolume(string appKey, float volume) =>
        ForApp(appKey, s => s.Volume.SetMasterVolume(Math.Clamp(volume, 0, 1), Context));

    public void SetAppMuted(string appKey, bool muted) => ForApp(appKey, s => s.Volume.SetMute(muted, Context));

    public void SetAppDevice(string appKey, string? deviceId)
    {
        if (_routing is null) throw new AudioException("This version of Windows can't send one app to its own device.");
        var processes = SessionsOf(appKey).Select(s => s.ProcessId).Where(id => id != 0).Distinct().ToArray();
        if (processes.Length == 0) throw new AudioException("That app has closed.");
        var results = processes.Select(id => _routing.Set(id, deviceId)).ToArray();
        _routes.Clear();
        // One helper process closing part-way is harmless, because Windows remembers the choice per program.
        if (results.All(r => r < 0))
            throw new AudioException("Windows didn't let Essentials move that app to another device.",
                Marshal.GetExceptionForHR(results[0]));
    }

    public AppIdentity Identify(uint processId) => _identities.Of(processId);

    public void Dispose()
    {
        foreach (var device in _devices) device.Dispose();
        _devices = [];
        _routing?.Dispose();
        Release(_enumerator);
    }

    private IEnumerable<Session> Sessions => _devices.SelectMany(d => d.Sessions);

    private IEnumerable<Session> SessionsOf(string appKey) =>
        Sessions.Where(s => string.Equals(s.App.Key, appKey, StringComparison.OrdinalIgnoreCase));

    private void ForApp(string appKey, Action<Session> action)
    {
        var changed = 0;
        Exception? failure = null;
        foreach (var session in SessionsOf(appKey))
        {
            try { action(session); changed++; }
            catch (Exception error) when (IsComFailure(error)) { failure = error; }
        }
        if (changed == 0) throw new AudioException("That app has stopped playing sound.", failure);
    }

    private Device Find(string deviceId) =>
        _devices.Find(d => d.Id == deviceId) ?? throw new AudioException("That output device is no longer connected.");

    /// <summary>Asked once per refresh, because every question goes to the audio service.</summary>
    private string? RouteOf(IReadOnlyList<uint> processIds)
    {
        if (_routing is null) return null;
        var key = string.Join(',', processIds);
        if (!_routes.TryGetValue(key, out var route))
            _routes[key] = route = processIds.Select(_routing.Get).FirstOrDefault(r => r is not null);
        return route;
    }

    private string? DefaultId(DeviceRole role)
    {
        // Fails when no output device is connected, which is a normal state.
        if (_enumerator.GetDefaultAudioEndpoint(DataFlow.Render, role, out var device) < 0) return null;
        try
        {
            device.GetId(out var id);
            return id;
        }
        finally { Release(device); }
    }

    private Device Open(IMMDeviceCollection collection, int index, string? defaultId)
    {
        collection.Item(index, out var device);
        try
        {
            device.GetId(out var id);
            device.OpenPropertyStore(0, out var store);
            string? name;
            try
            {
                store.GetValue(PropertyKey.FriendlyName, out var value);
                name = value.TakeText();
            }
            finally { Release(store); }

            device.Activate(typeof(IAudioEndpointVolume).GUID, AllContexts, 0, out var volume);
            var opened = new Device(id, name ?? "Unnamed device", id == defaultId, (IAudioEndpointVolume)volume);
            try
            {
                device.Activate(typeof(IAudioMeterInformation).GUID, AllContexts, 0, out var meter);
                opened.Meter = (IAudioMeterInformation)meter;
            }
            catch (Exception error) when (IsComFailure(error)) { _log($"No level meter for {opened.Name}", error); }
            try { AddSessions(device, opened); }
            catch (Exception error) when (IsComFailure(error))
            {
                _appsUnreadable = true;
                _log($"Could not list the apps on {opened.Name}", error);
            }
            return opened;
        }
        finally { Release(device); }
    }

    private void AddSessions(IMMDevice device, Device target)
    {
        device.Activate(typeof(IAudioSessionManager2).GUID, AllContexts, 0, out var managerObject);
        IAudioSessionEnumerator? sessions = null;
        try
        {
            ((IAudioSessionManager2)managerObject).GetSessionEnumerator(out sessions);
            sessions.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                object? control = null;
                try
                {
                    sessions.GetSession(i, out control);
                    var details = (IAudioSessionControl2)control;
                    details.GetState(out var state);
                    if (state != SessionState.Expired)
                    {
                        // Zero is "yes" here. A positive result means "no" and is not a failure.
                        var isSystem = details.IsSystemSoundsSession() == 0;
                        uint processId = 0;
                        if (!isSystem) Marshal.ThrowExceptionForHR(details.GetProcessId(out processId));
                        target.Sessions.Add(new Session(control, isSystem || processId == 0
                            ? AppIdentity.SystemSounds : _identities.Of(processId), processId));
                        control = null;
                    }
                }
                catch (Exception error) when (IsComFailure(error)) { _log("Could not read an app's sound", error); }
                finally { Release(control); }
            }
        }
        finally
        {
            Release(sessions);
            Release(managerObject);
        }
    }

    /// <summary>An app or device can close between two readings. It then simply drops out.</summary>
    private static T? Try<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception error) when (IsComFailure(error)) { return null; }
    }

    internal static bool IsComFailure(Exception error) =>
        error is COMException or InvalidCastException or NotImplementedException or ArgumentException
            or UnauthorizedAccessException or System.IO.FileNotFoundException;

    private static void Release(object? com)
    {
        if (com is not null) Marshal.ReleaseComObject(com);
    }

    private sealed class Device(string id, string name, bool isDefault, IAudioEndpointVolume volume) : IDisposable
    {
        public string Id => id;
        public string Name => name;
        public IAudioEndpointVolume Volume => volume;
        public IAudioMeterInformation? Meter { get; set; }
        public List<Session> Sessions { get; } = [];

        public DeviceReading Read()
        {
            volume.GetMasterVolumeLevelScalar(out var level);
            volume.GetMute(out var muted);
            var peak = 0f;
            Meter?.GetPeakValue(out peak);
            return new DeviceReading(id, name, isDefault, level, muted, peak);
        }

        public void Dispose()
        {
            foreach (var session in Sessions) session.Dispose();
            Release(Meter);
            Release(volume);
        }
    }

    /// <summary>One COM object that answers to three interfaces.</summary>
    private sealed class Session(object control, AppIdentity app, uint processId) : IDisposable
    {
        private readonly IAudioMeterInformation? _meter = control as IAudioMeterInformation;

        public AppIdentity App => app;
        public uint ProcessId => processId;
        public ISimpleAudioVolume Volume { get; } = (ISimpleAudioVolume)control;

        public SessionReading? Read()
        {
            ((IAudioSessionControl2)control).GetState(out var state);
            if (state == SessionState.Expired) return null;
            Volume.GetMasterVolume(out var level);
            Volume.GetMute(out var muted);
            var peak = 0f;
            _meter?.GetPeakValue(out peak);
            return new SessionReading(app, processId, level, muted, peak, state == SessionState.Active);
        }

        public void Dispose() => Release(control);
    }
}
