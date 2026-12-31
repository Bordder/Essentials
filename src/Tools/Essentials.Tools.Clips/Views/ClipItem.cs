using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Essentials.Tools.Clips.Engine;

namespace Essentials.Tools.Clips.Views;

/// <summary>One clip in the library. Its picture and length arrive a moment later.</summary>
public sealed class ClipItem(FileInfo file) : INotifyPropertyChanged
{
    public static readonly string[] Extensions = [".mp4", ".mkv", ".mov", ".webm", ".avi", ".m4v", ".gif"];

    public string Path { get; } = file.FullName;
    public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(file.Name);
    public DateTime Changed { get; } = file.LastWriteTime;
    public long Size { get; } = file.Length;
    public string Details { get; } = $"{Day(file.LastWriteTime)}, {ClipMath.Bytes(file.Length)}{(file.Extension.Equals(".gif", StringComparison.OrdinalIgnoreCase) ? ", GIF" : "")}";
    public string Length { get; private set; } = "…";
    public ImageSource? Picture { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    private static string Day(DateTime time) =>
        time.Date == DateTime.Today ? "Today " + time.ToString("t", CultureInfo.CurrentCulture)
        : time.Date == DateTime.Today.AddDays(-1) ? "Yesterday"
        : time.ToString("d", CultureInfo.CurrentCulture);

    /// <summary>Safe on a background thread.</summary>
    public void LoadPicture()
    {
        try
        {
            var still = StillPicture.Grab(Path, null, 400, 226);
            Length = still is null ? "" : ClipMath.Clock(still.Details.Duration);
            if (still is { Width: > 0 }) Picture = ToImage(still);
        }
        catch (Exception error) when (error is MediaException or IOException) { Length = "Can't be read"; }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public static BitmapSource ToImage(StillPicture still)
    {
        var image = BitmapSource.Create(still.Width, still.Height, 96, 96, PixelFormats.Bgr32, null, still.Pixels, still.Stride);
        image.Freeze();
        return image;
    }
}
