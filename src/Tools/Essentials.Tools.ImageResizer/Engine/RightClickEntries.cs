using Essentials.Core;

namespace Essentials.ImageResizer;

/// <summary>The entries in Explorer's menu: one for each size, and one that opens the window to choose.</summary>
public static class RightClickEntries
{
    private const string SizePrefix = "size-";
    // Explorer shows at most 16 entries in a submenu, and one of them is "Choose a size".
    private const int MostSizes = 15;

    public static ExplorerMenuItem[] For(ResizerSettings settings) =>
    [
        .. settings.Sizes.Take(MostSizes).Select((size, index) => new ExplorerMenuItem($"{SizePrefix}{index}", Text(size), [.. PictureFiles.Extensions])),
        new("choose", "Choose a size...", [.. PictureFiles.Extensions]),
    ];

    /// <summary>The size behind an entry, or null when the person should choose.</summary>
    public static SizePreset? Find(ResizerSettings settings, string action) =>
        action.StartsWith(SizePrefix, StringComparison.Ordinal) && int.TryParse(action[SizePrefix.Length..], out var index)
            ? settings.Sizes.ElementAtOrDefault(index)
            : null;

    private static string Text(SizePreset size)
    {
        var text = size.Name == size.Describe() ? size.Name : $"{size.Name} ({size.Describe()})";
        return text.Replace("&", "&&");
    }
}
