namespace Essentials.ImageResizer;

public enum SizeUnit { Pixels, Percent }

/// <summary>What happens when the picture and the box have different shapes.</summary>
public enum FitMode
{
    /// <summary>The whole picture fits inside the box.</summary>
    Fit,
    /// <summary>The picture fills the box and what sticks out is cut off.</summary>
    Fill,
    /// <summary>The picture is forced into the box, even if it looks squashed.</summary>
    Stretch,
}

public enum OutputFormat { Same, Jpeg, Png, WebP }

public enum SaveMode
{
    /// <summary>A new file beside the original.</summary>
    Copy,
    /// <summary>The new picture takes the original's place, and the original goes to the Recycle Bin.</summary>
    Replace,
    /// <summary>A new file in a folder the person chose.</summary>
    Folder,
}

/// <summary>A named size. A side of 0 follows from the other side.</summary>
public sealed record SizePreset(string Name, int Width, int Height, SizeUnit Unit = SizeUnit.Pixels, FitMode Fit = FitMode.Fit)
{
    public const int MaxPixels = 30_000;
    public const int MaxPercent = 1_000;

    /// <summary>The size in words, such as "1280 × 720" or "50%".</summary>
    public string Describe()
    {
        if (Unit == SizeUnit.Percent)
            return Height == 0 || Height == Width ? $"{Width}%" : Width == 0 ? $"{Height}%" : $"{Width}% × {Height}%";
        if (Height == 0) return $"{Width} wide";
        if (Width == 0) return $"{Height} high";
        return $"{Width} × {Height}";
    }

    /// <summary>What is wrong with the size, in words for the person, or null when it can be used.</summary>
    public string? Problem()
    {
        var max = Unit == SizeUnit.Percent ? MaxPercent : MaxPixels;
        if (Width < 0 || Height < 0) return "A size can't be negative.";
        if (Width == 0 && Height == 0) return "Enter a width, a height or both.";
        if (Width > max || Height > max)
            return Unit == SizeUnit.Percent ? $"The most is {MaxPercent}%." : $"The most is {MaxPixels} pixels a side.";
        if (Unit == SizeUnit.Pixels && Fit != FitMode.Fit && (Width == 0 || Height == 0))
            return "Fill and stretch need both a width and a height.";
        return null;
    }
}

public sealed record ResizeOptions
{
    public SaveMode Save { get; init; } = SaveMode.Copy;
    public string Folder { get; init; } = "";
    public string NamePattern { get; init; } = FileNames.DefaultPattern;
    public OutputFormat Format { get; init; } = OutputFormat.Same;
    public int Quality { get; init; } = 90;
    /// <summary>Never makes a picture bigger than it was.</summary>
    public bool OnlyShrink { get; init; } = true;
    /// <summary>Turns the box on its side for a portrait picture, so 1920 × 1080 also works for phone photos.</summary>
    public bool TurnForPortrait { get; init; } = true;
    /// <summary>Drops location, camera and other hidden details. Colours are kept.</summary>
    public bool RemoveDetails { get; init; }
    public bool KeepDate { get; init; }
}
