using Essentials.Core;
using ImageMagick;

namespace Essentials.ImageResizer;

/// <summary>One picture in the list.</summary>
public sealed class PictureRow(string path) : Observable
{
    private int _width, _height;
    private long _bytes;

    public string Path { get; private set; } = path;
    public string Name => System.IO.Path.GetFileName(Path);
    public string Detail { get; private set; } = "";
    public bool IsProblem { get; private set; }
    public ResizeStatus? Status { get; private set; }
    /// <summary>True after a run when the person should read what happened to this one.</summary>
    public bool HasNote { get; private set; }

    /// <summary>Reads only the start of the file. A file that can't be read is explained when it is resized.</summary>
    public void Measure()
    {
        try
        {
            using var file = File.OpenRead(Path);
            var info = new MagickImageInfo(file);
            var turned = info.Orientation is Orientation.LeftTop or Orientation.RightTop or Orientation.RightBottom or Orientation.LeftBottom;
            (_width, _height) = turned ? ((int)info.Height, (int)info.Width) : ((int)info.Width, (int)info.Height);
            _bytes = file.Length;
        }
        catch (Exception error) when (error is MagickException or IOException or UnauthorizedAccessException) { }
    }

    public void Preview(SizePreset? preset, ResizeOptions options)
    {
        Status = null;
        HasNote = false;
        IsProblem = false;
        if (_width == 0) Detail = "";
        else if (preset is null) Detail = $"{_width} × {_height}";
        else
        {
            var plan = SizeMath.Plan(_width, _height, preset, options.OnlyShrink, options.TurnForPortrait);
            Detail = (plan.CropWidth, plan.CropHeight) == (_width, _height)
                ? $"{_width} × {_height}, stays that size"
                : $"{_width} × {_height} to {plan.CropWidth} × {plan.CropHeight}";
        }
        RaiseAll();
    }

    public void Finish(ResizeResult result, bool replaced)
    {
        Status = result.Status;
        IsProblem = result.Status == ResizeStatus.Failed;
        HasNote = result.Message.Length > 0;
        Detail = result.Status == ResizeStatus.Done
            ? $"{result.Width} × {result.Height}, {Size(result.BytesBefore)} to {Size(result.BytesAfter)}. {result.Message}".Trim()
            : result.Message;
        if (replaced && result is { Status: ResizeStatus.Done, Output: { } output })
        {
            Path = output;
            (_width, _height, _bytes) = (result.Width, result.Height, result.BytesAfter);
        }
        RaiseAll();
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1_000_000 => $"{Math.Max(1, bytes / 1000.0):0} KB",
        < 1_000_000_000 => $"{bytes / 1e6:0.0} MB",
        _ => $"{bytes / 1e9:0.0} GB",
    };

    private void RaiseAll()
    {
        Raise(nameof(Path));
        Raise(nameof(Name));
        Raise(nameof(Detail));
        Raise(nameof(IsProblem));
        Raise(nameof(Status));
    }
}
