using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media.Imaging;

namespace Essentials.Tools.ClipboardHistory;

/// <summary>Small versions of the pictures, made when a row first shows. Full pictures stay on the disk.</summary>
internal sealed class PictureCache(HistoryStore store)
{
    private const int ThumbHeight = 88; // twice the size of a row's picture, for sharp high-DPI screens

    private readonly ConcurrentDictionary<string, byte[]> _unsaved = [];
    private readonly ConcurrentDictionary<string, Task<BitmapSource?>> _thumbs = [];

    /// <summary>Keeps a new picture at hand until it is on the disk.</summary>
    public void Remember(string id, byte[] png) => _unsaved[id] = png;
    public void Saved(string id) => _unsaved.TryRemove(id, out _);

    public void Forget(string id)
    {
        _unsaved.TryRemove(id, out _);
        _thumbs.TryRemove(id, out _);
    }

    public byte[]? Bytes(string id) => _unsaved.TryGetValue(id, out var png) ? png : store.ReadPicture(id);

    public Task<BitmapSource?> Thumb(string id) => _thumbs.GetOrAdd(id, _ => Task.Run(() => Decode(id, ThumbHeight)));

    public Task<BitmapSource?> Full(string id) => Task.Run(() => Decode(id, 0));

    private BitmapSource? Decode(string id, int height)
    {
        if (Bytes(id) is not { } png) return null;
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            picture.DecodePixelHeight = height;
            picture.StreamSource = new MemoryStream(png);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException or IOException or System.Runtime.InteropServices.COMException or ArgumentException) { return null; }
    }
}
