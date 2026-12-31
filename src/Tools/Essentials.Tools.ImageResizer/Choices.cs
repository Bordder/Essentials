using System.Diagnostics;
using Essentials.ImageResizer;

namespace Essentials.Tools.ImageResizer;

/// <summary>The drop-down texts.</summary>
public static class Choices
{
    public static KeyValuePair<SizeUnit, string>[] Units { get; } = [new(SizeUnit.Pixels, "pixels"), new(SizeUnit.Percent, "percent")];

    public static KeyValuePair<FitMode, string>[] Fits { get; } =
    [
        new(FitMode.Fit, "Fit inside, keep everything"),
        new(FitMode.Fill, "Fill, cut off what sticks out"),
        new(FitMode.Stretch, "Stretch to the exact size"),
    ];

    public static KeyValuePair<SaveMode, string>[] Saves { get; } =
    [
        new(SaveMode.Copy, "Next to the original"),
        new(SaveMode.Replace, "Replace the original"),
        new(SaveMode.Folder, "In a folder I choose"),
    ];

    public static KeyValuePair<OutputFormat, string>[] Formats { get; } =
    [
        new(OutputFormat.Same, "Same as the original"),
        new(OutputFormat.Jpeg, "JPEG"),
        new(OutputFormat.Png, "PNG"),
        new(OutputFormat.WebP, "WebP"),
    ];

    public static void ShowInFolder(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
}
