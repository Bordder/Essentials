using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.AppLauncher;

/// <summary>Loads icons one at a time on its own thread, because the Windows shell wants a single-threaded caller.</summary>
internal sealed class IconCache : IDisposable
{
    private const int Pixels = 64; // Shown at 32, so it stays sharp on a 200% screen.

    private readonly ConcurrentDictionary<string, ImageSource?> _icons = [];
    private readonly BlockingCollection<(LaunchItem Item, Action<ImageSource> Ready)> _queue = [];

    public IconCache()
    {
        var thread = new Thread(Work) { IsBackground = true, Name = "App Launcher icons" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Returns the icon at once when it is known. Otherwise calls back later, on the loader's thread.</summary>
    public ImageSource? Get(LaunchItem item, Action<ImageSource> ready)
    {
        if (item.Kind is ItemKind.Setting or ItemKind.Command or ItemKind.Web or ItemKind.Answer or ItemKind.File) return null;
        if (_icons.TryGetValue(item.Id, out var icon)) return icon;
        if (!_queue.IsAddingCompleted) _queue.Add((item, ready));
        return null;
    }

    /// <summary>Forgets failed icons, so an app that was still installing gets another try.</summary>
    public void RetryMissing()
    {
        foreach (var (id, icon) in _icons)
            if (icon is null) _icons.TryRemove(id, out _);
    }

    public void Dispose() => _queue.CompleteAdding();

    private void Work()
    {
        foreach (var (item, ready) in _queue.GetConsumingEnumerable())
        {
            if (!_icons.TryGetValue(item.Id, out var icon)) _icons[item.Id] = icon = Load(item);
            if (icon is not null) ready(icon);
        }
    }

    private static ImageSource? Load(LaunchItem item)
    {
        var path = item.IconPath ?? Environment.ExpandEnvironmentVariables(item.Target);
        try
        {
            if (Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".png")) return Shell.Icon(path, Pixels);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // Otherwise the file stays locked.
            image.DecodePixelWidth = Pixels;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null; // A missing or damaged icon only means the plain symbol is shown.
        }
    }
}
