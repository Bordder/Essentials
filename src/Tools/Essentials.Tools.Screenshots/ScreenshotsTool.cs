using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Essentials.Core;

namespace Essentials.Tools.Screenshots;

public enum CaptureKind { Area, Screen, Window, Repeat, Text }

public sealed class ScreenshotsTool : ITool
{
    private readonly List<EditorWindow> _editors = [];
    private readonly Dictionary<CaptureKind, IDisposable> _keys = [];
    private IToolContext _context = null!;
    private TextCopier _text = null!;
    private PixelRect? _lastArea;
    private bool _capturing;

    public string Id => "screenshots";

    internal ScreenshotsSettings Settings { get; private set; } = new();
    internal PictureOutput Output { get; private set; } = null!;
    internal bool CanRepeat => _lastArea is not null;

    /// <summary>Shortcuts that Windows refused because something else has them.</summary>
    internal HashSet<CaptureKind> TakenKeys { get; } = [];

    /// <summary>Something the page shows has changed.</summary>
    internal event Action? Changed;

    public void Start(IToolContext context)
    {
        _context = context;
        Settings = context.Settings.Load<ScreenshotsSettings>();
        Output = new PictureOutput(Settings, context.Log);
        _text = new TextCopier(Settings, context.Log);
        RegisterKeys();
    }

    public object CreateView() => new ScreenshotsView(this);

    public void Stop()
    {
        foreach (var editor in _editors.ToArray())
        {
            try { editor.CloseForExit(); }
            catch (Exception error) { _context.Log("Could not keep an open picture", error); }
        }
        SaveSettings();
    }

    internal void Log(string message, Exception error) => _context.Log(message, error);

    // ---- Settings and shortcuts ----

    internal void SaveSettings()
    {
        try { _context.Settings.Save(Settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _context.Log("Could not save settings", error); }
    }

    internal string KeyText(CaptureKind kind) => kind switch
    {
        CaptureKind.Area => Settings.AreaKey,
        CaptureKind.Screen => Settings.ScreenKey,
        CaptureKind.Window => Settings.WindowKey,
        CaptureKind.Text => Settings.TextKey,
        _ => "",
    };

    internal void SetKey(CaptureKind kind, string text)
    {
        if (kind == CaptureKind.Area) Settings.AreaKey = text;
        else if (kind == CaptureKind.Screen) Settings.ScreenKey = text;
        else if (kind == CaptureKind.Text) Settings.TextKey = text;
        else Settings.WindowKey = text;
        SaveSettings();
    }

    /// <summary>Lets go of the shortcuts, so that a new one can be typed without starting a capture.</summary>
    internal void ReleaseKeys()
    {
        foreach (var key in _keys.Values) key.Dispose();
        _keys.Clear();
        TakenKeys.Clear();
    }

    internal void RegisterKeys()
    {
        ReleaseKeys();
        foreach (var kind in new[] { CaptureKind.Area, CaptureKind.Screen, CaptureKind.Window, CaptureKind.Text })
        {
            if (!Hotkey.TryParse(KeyText(kind), out var hotkey)) continue;
            if (_context.Hotkeys.TryRegister(hotkey, () => _ = CaptureAsync(kind, 0, null)) is { } registration) _keys[kind] = registration;
            else TakenKeys.Add(kind);
        }
        Changed?.Invoke();
    }

    // ---- Capture ----

    /// <summary>Takes a picture. Pass the app's own window to keep it out of the picture.</summary>
    internal async Task CaptureAsync(CaptureKind kind, int delaySeconds, Window? hide)
    {
        if (_capturing) return;
        _capturing = true;
        try
        {
            Toast.HideCurrent();
            Shot? shot;
            if (hide is not null) SetAnimated(hide, false);
            hide?.Hide();
            try
            {
                for (var left = delaySeconds; left > 0; left--)
                {
                    Toast.Show($"Capturing in {left}", TimeSpan.FromSeconds(2));
                    await Task.Delay(1000);
                }
                Toast.HideCurrent();
                // Gives Windows a moment to repaint what was behind the hidden windows.
                if (hide is not null || delaySeconds > 0) await Task.Delay(200);
                shot = await TakeAsync(kind);
            }
            finally
            {
                // The app comes back first, so that the new picture opens in front of it.
                if (hide is not null)
                {
                    hide.Show();
                    SetAnimated(hide, true);
                }
            }
            if (shot is null) hide?.Activate();
            else if (kind == CaptureKind.Text)
            {
                Toast.Show("Reading the text...", TimeSpan.FromSeconds(30));
                Toast.Show(await _text.CopyAsync(shot), TimeSpan.FromSeconds(4));
            }
            else Deliver(shot);
        }
        catch (Exception error)
        {
            _context.Log("Could not capture", error);
            Toast.Show($"Could not take the screenshot: {error.Message}", TimeSpan.FromSeconds(6));
        }
        finally
        {
            _capturing = false;
            Changed?.Invoke();
        }
    }

    private static void SetAnimated(Window window, bool animated)
    {
        var off = animated ? 0 : 1;
        _ = Native.DwmSetNumber(new WindowInteropHelper(window).Handle, Native.NoTransitions, ref off, 4);
    }

    private async Task<Shot?> TakeAsync(CaptureKind kind)
    {
        var desktop = Desktop.Take(Settings.IncludePointer && kind != CaptureKind.Text);
        PixelRect? area = kind switch
        {
            CaptureKind.Area => await AreaPicker.PickAsync(desktop),
            CaptureKind.Text => await AreaPicker.PickAsync(desktop, "Drag over the text to copy, or click a window to read all of it.   A: everything   Esc: cancel"),
            CaptureKind.Repeat => _lastArea,
            CaptureKind.Window => desktop.ActiveWindow ?? desktop.ScreenUnderPointer(),
            _ => desktop.ScreenUnderPointer(),
        };
        if (area is not { } wanted) return null;
        // A remembered area can be off the desktop after a screen was unplugged.
        var inside = wanted.Intersect(desktop.Bounds);
        if (inside.IsEmpty) throw new InvalidOperationException("That area is no longer on any screen.");
        if (kind == CaptureKind.Area) _lastArea = inside;
        return desktop.Crop(inside);
    }

    private void Deliver(Shot shot)
    {
        if (Settings.After == AfterCapture.OpenEditor)
        {
            OpenEditor(shot);
            return;
        }

        var lines = new List<string>();
        if (Settings.After is AfterCapture.Copy or AfterCapture.CopyAndSave) lines.Add(Output.Copy(shot.Bitmap) ?? "Screenshot copied");
        if (Settings.After is AfterCapture.Save or AfterCapture.CopyAndSave)
        {
            try { lines.Add($"Saved as {Path.GetFileName(Output.Save(shot.Bitmap, null))}"); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _context.Log("Could not save", error);
                // The picture would be gone otherwise.
                OpenEditor(shot);
                lines.Add($"Could not save, so the picture is open instead: {error.Message}");
            }
        }
        Toast.Show(string.Join("\n", lines), TimeSpan.FromSeconds(3));
    }

    internal void OpenEditor(Shot shot)
    {
        var unit = Application.Current.MainWindow is { } main ? VisualTreeHelper.GetDpi(main).DpiScaleX : 1;
        var editor = new EditorWindow(shot, Settings, Output, _text, unit);
        editor.Closed += (_, _) =>
        {
            _editors.Remove(editor);
            SaveSettings();
        };
        _editors.Add(editor);
        editor.Show();
        editor.Activate();
    }
}
