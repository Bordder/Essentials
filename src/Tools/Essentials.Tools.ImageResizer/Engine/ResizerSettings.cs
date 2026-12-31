namespace Essentials.ImageResizer;

/// <summary>Everything the tool remembers. It can be edited by hand, so <see cref="ResizerModel"/> checks it.</summary>
public sealed class ResizerSettings
{
    public List<SizePreset> Sizes { get; set; } =
    [
        new("Small", 1280, 720),
        new("Medium", 1920, 1080),
        new("Large", 3840, 2160),
        new("Square", 1080, 1080, SizeUnit.Pixels, FitMode.Fill),
        new("Half", 50, 0, SizeUnit.Percent),
    ];

    /// <summary>The name of the chosen size. Empty means the custom size.</summary>
    public string Selected { get; set; } = "Small";
    public SizePreset Custom { get; set; } = new("Custom", 1600, 0);
    public ResizeOptions Options { get; set; } = new();
}
