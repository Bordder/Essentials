using System.Collections.ObjectModel;
using System.Windows.Media;
using Essentials.Core;
using Essentials.Tools.VolumeMixer.Apps;
using Essentials.Tools.VolumeMixer.Audio;

namespace Essentials.Tools.VolumeMixer.UI;

/// <summary>A line with a volume, a mute button and a level meter.</summary>
public abstract class LevelRow(MixerModel mixer) : Observable
{
    // While someone drags, Windows still reports the older value for a moment. Showing it would make the slider jump.
    private const int HoldMilliseconds = 400;

    private long _changedAt = -HoldMilliseconds;
    private double _volume;
    private bool _muted;
    private double _peak;
    private string? _note;

    public abstract string Name { get; }

    public double Volume
    {
        get => _volume;
        set
        {
            value = Math.Clamp(Math.Round(value), 0, 100);
            if (value == _volume) return;
            _volume = value;
            _changedAt = Environment.TickCount64;
            SendVolume((float)(value / 100));
            Raise();
            if (IsMuted) IsMuted = false; // Moving the slider means wanting to hear it.
        }
    }

    public bool IsMuted
    {
        get => _muted;
        set
        {
            if (value == _muted) return;
            _muted = value;
            _changedAt = Environment.TickCount64;
            SendMuted(value);
            RaiseMuted();
        }
    }

    public double Peak { get => _peak; private set { if (value != _peak) { _peak = value; Raise(); } } }

    public string MuteLabel => IsMuted ? $"Unmute {Name}" : $"Mute {Name}";

    /// <summary>What went wrong with the last change here, or what to know about it.</summary>
    public string? Note { get => _note; protected set { if (value != _note) { _note = value; Raise(); } } }

    protected MixerModel Mixer => mixer;

    protected void Do(Action<IAudio> action, bool refreshAfter = false, Action? undo = null)
    {
        Note = null;
        mixer.Worker.Do(action, message => { Note = message; undo?.Invoke(); }, refreshAfter: refreshAfter);
    }

    protected abstract void SendVolume(float volume);
    protected abstract void SendMuted(bool muted);

    protected void Show(float volume, bool muted, float peak)
    {
        // Falls gently instead of flickering.
        var level = Math.Max(muted ? 0 : peak, _peak * 0.82);
        Peak = level < 0.005 ? 0 : level;

        if (Environment.TickCount64 - _changedAt < HoldMilliseconds) return;
        var percent = Math.Round(volume * 100d);
        if (percent != _volume) { _volume = percent; Raise(nameof(Volume)); }
        if (muted != _muted) { _muted = muted; RaiseMuted(); }
    }

    private void RaiseMuted()
    {
        Raise(nameof(IsMuted));
        Raise(nameof(MuteLabel));
    }
}

public sealed class DeviceRow(MixerModel mixer, DeviceReading first) : LevelRow(mixer)
{
    private bool _isDefault = first.IsDefault;

    public string Id { get; } = first.Id;
    public override string Name { get; } = first.Name;

    public bool IsDefault
    {
        get => _isDefault;
        set
        {
            // The radio button also reports the row it switches off. Only the new choice matters.
            if (value && !_isDefault) Do(a => a.MakeDefault(Id), refreshAfter: true, undo: ShowDefault);
        }
    }

    public bool InShortcut
    {
        get => !Mixer.Settings.SkippedDevices.Contains(Id);
        set
        {
            if (value) Mixer.Settings.SkippedDevices.Remove(Id);
            else if (InShortcut) Mixer.Settings.SkippedDevices.Add(Id);
            Mixer.SaveSettings();
            Raise();
        }
    }

    public void Show(DeviceReading reading)
    {
        Show(reading.Volume, reading.Muted, reading.Peak);
        if (reading.IsDefault == _isDefault) return;
        _isDefault = reading.IsDefault;
        ShowDefault();
    }

    protected override void SendVolume(float volume) => Do(a => a.SetDeviceVolume(Id, volume));
    protected override void SendMuted(bool muted) => Do(a => a.SetDeviceMuted(Id, muted));

    private void ShowDefault() => Raise(nameof(IsDefault));
}

/// <summary>An entry in an app's device list. A null id means the Windows default.</summary>
public sealed record DeviceChoice(string? Id, string Name)
{
    public static readonly DeviceChoice Default = new(null, "Windows default");
    public override string ToString() => Name;
}

public sealed class AppRow : LevelRow
{
    // After a device change, readings can carry the old device for a moment.
    private const int SettleMilliseconds = 400;

    private long _movedAt = -SettleMilliseconds;
    private string _name;
    private ImageSource? _icon;
    private DeviceChoice _device = DeviceChoice.Default;
    private IReadOnlyList<DeviceChoice> _devices = [DeviceChoice.Default];

    public AppRow(MixerModel mixer, AppIdentity app) : base(mixer)
    {
        App = app;
        _name = app.FallbackName;
        if (app.Path is not null) _ = LoadLook();
    }

    public AppIdentity App { get; }
    public override string Name => _name;
    public ImageSource? Icon => _icon;
    public bool HasIcon => _icon is not null;
    public bool IsSystemSounds => App.Key == AppIdentity.SystemSounds.Key;
    public string DeviceLabel => $"Output device for {Name}";
    public bool CanRoute { get; private set; }

    public IReadOnlyList<DeviceChoice> Devices => _devices;

    public DeviceChoice? Device
    {
        get => _device;
        set
        {
            // The list writes null while its choices are being replaced.
            if (value is null || value == _device) return;
            var before = _device;
            _device = value;
            Raise();
            _movedAt = Environment.TickCount64;
            Do(a => a.SetAppDevice(App.Key, value.Id), refreshAfter: true, undo: () => { _device = before; Raise(); });
            Note = $"If {Name} still plays on the old device, restart it. Some apps have their own device setting, which wins over this one.";
        }
    }

    public void Show(AppReading reading, IReadOnlyList<DeviceChoice> choices, bool canRoute)
    {
        Show(reading.Volume, reading.Muted, reading.Peak);
        if (CanRoute != (canRoute && !IsSystemSounds)) { CanRoute = !CanRoute; Raise(nameof(CanRoute)); }

        var chosen = choices.FirstOrDefault(c => string.Equals(c.Id, reading.DeviceId, StringComparison.OrdinalIgnoreCase));
        if (chosen is null)
        {
            // Windows keeps the choice for when the device comes back, so say that and keep it too.
            chosen = new DeviceChoice(reading.DeviceId, "Unplugged device");
            choices = [.. choices, chosen];
        }
        if (!choices.SequenceEqual(_devices)) { _devices = choices; Raise(nameof(Devices)); Raise(nameof(Device)); }
        if (chosen != _device && Environment.TickCount64 - _movedAt >= SettleMilliseconds) { _device = chosen; Raise(nameof(Device)); }
    }

    protected override void SendVolume(float volume) => Do(a => a.SetAppVolume(App.Key, volume));
    protected override void SendMuted(bool muted) => Do(a => a.SetAppMuted(App.Key, muted));

    private async Task LoadLook()
    {
        var (name, icon) = await ShellLook.LoadAsync(App);
        if (!string.IsNullOrWhiteSpace(name)) _name = name;
        _icon = icon;
        foreach (var property in new[] { nameof(Name), nameof(Icon), nameof(HasIcon), nameof(MuteLabel), nameof(DeviceLabel) })
            Raise(property);
    }
}

/// <summary>What the mixer page shows.</summary>
public sealed class MixerModel : Observable
{
    private readonly Action _save;
    private IReadOnlyList<DeviceChoice> _choices = [DeviceChoice.Default];
    private bool _loaded;
    private bool _canRoute = true;
    private bool _appsUnreadable;
    private string? _problem;

    public MixerModel(AudioWorker worker, MixerSettings settings, Action save)
    {
        Worker = worker;
        Settings = settings;
        _save = save;
    }

    public MixerSettings Settings { get; }
    internal AudioWorker Worker { get; }
    public ObservableCollection<DeviceRow> Devices { get; } = [];
    public ObservableCollection<AppRow> Apps { get; } = [];

    public bool NoDevices => _loaded && _problem is null && Devices.Count == 0;
    public bool NoApps => _loaded && Devices.Count > 0 && Apps.Count == 0 && !_appsUnreadable;
    public bool AppsUnreadable => _loaded && _appsUnreadable;
    public bool CannotRoute => _loaded && Devices.Count > 0 && !_canRoute;

    /// <summary>Something that is wrong, in words for the person.</summary>
    public string? Problem { get => _problem; private set { if (value != _problem) { _problem = value; Raise(); } } }

    public bool ShowMessages
    {
        get => Settings.ShowMessages;
        set { Settings.ShowMessages = value; SaveSettings(); Raise(); }
    }

    public void Attach() => Worker.Updated += Show;
    public void Detach() => Worker.Updated -= Show;
    public void Watch(bool watching) => Worker.Watch(watching);
    public void SaveSettings() => _save();

    public void Show(Snapshot snapshot)
    {
        Problem = snapshot.Problem;
        _canRoute = snapshot.CanRouteApps;
        _appsUnreadable = snapshot.AppsUnreadable;

        // The name is part of the key, so a renamed device gets a fresh row.
        Match(Devices, snapshot.Devices, (row, d) => row.Id == d.Id && row.Name == d.Name, d => new DeviceRow(this, d));
        for (var i = 0; i < Devices.Count; i++) Devices[i].Show(snapshot.Devices[i]);

        var choices = snapshot.Devices.Select(d => new DeviceChoice(d.Id, d.Name)).Prepend(DeviceChoice.Default).ToArray();
        if (!choices.SequenceEqual(_choices)) _choices = choices;
        Match(Apps, snapshot.Apps, (row, a) => row.App.Key == a.App.Key, a => new AppRow(this, a.App));
        for (var i = 0; i < Apps.Count; i++) Apps[i].Show(snapshot.Apps[i], _choices, _canRoute);

        _loaded = true;
        Raise(nameof(NoDevices));
        Raise(nameof(NoApps));
        Raise(nameof(AppsUnreadable));
        Raise(nameof(CannotRoute));
    }

    /// <summary>Changes only the rows that differ, so a row being dragged is never replaced.</summary>
    private static void Match<TRow, TItem>(ObservableCollection<TRow> rows, IReadOnlyList<TItem> items,
        Func<TRow, TItem, bool> same, Func<TItem, TRow> create)
    {
        for (var i = rows.Count - 1; i >= 0; i--)
            if (!items.Any(item => same(rows[i], item))) rows.RemoveAt(i);
        for (var i = 0; i < items.Count; i++)
        {
            var at = i;
            while (at < rows.Count && !same(rows[at], items[i])) at++;
            if (at == rows.Count) rows.Insert(i, create(items[i]));
            else if (at != i) rows.Move(at, i);
        }
    }
}
