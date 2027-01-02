using System.IO;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace Essentials.Tools.Screenshots;

public enum AfterCapture { OpenEditor, Copy, Save, CopyAndSave }

public enum PictureFormat { Png, Jpeg }

/// <summary>Saved as JSON.</summary>
public sealed class ScreenshotsSettings
{
    public string AreaKey { get; set; } = "Shift+PrintScreen";
    public string ScreenKey { get; set; } = "Ctrl+PrintScreen";
    public string WindowKey { get; set; } = "Ctrl+Shift+PrintScreen";
    public string TextKey { get; set; } = "Ctrl+Alt+T";
    /// <summary>A language code such as "en-GB", or empty to follow Windows.</summary>
    public string TextLanguage { get; set; } = "";
    public bool TextAsParagraph { get; set; }
    public AfterCapture After { get; set; } = AfterCapture.OpenEditor;
    public PictureFormat Format { get; set; } = PictureFormat.Png;
    public bool IncludePointer { get; set; }
    public string? Folder { get; set; }

    public EditTool Tool { get; set; } = EditTool.Arrow;
    public bool Filled { get; set; }
    public HideStyle Hide { get; set; } = HideStyle.Blur;

    /// <summary>The last slider position of each editor tool.</summary>
    public Dictionary<EditTool, int> Sizes { get; set; } = [];

    /// <summary>The last colours. Highlighter and Hide keep their own, and the other tools share Arrow's.</summary>
    public Dictionary<EditTool, string> Colours { get; set; } = [];

    [JsonIgnore]
    public string FolderOrDefault => string.IsNullOrWhiteSpace(Folder)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Essentials")
        : Folder;

    public Color ColourOf(EditTool tool)
    {
        var key = ColourKey(tool);
        try
        {
            if (Colours.TryGetValue(key, out var saved)) return (Color)ColorConverter.ConvertFromString(saved);
        }
        catch (Exception error) when (error is FormatException or NotSupportedException) { }
        return key switch
        {
            EditTool.Highlighter => Color.FromRgb(0xFF, 0xD4, 0x2E),
            EditTool.Hide => Color.FromRgb(0x11, 0x11, 0x11),
            _ => Color.FromRgb(0xE5, 0x35, 0x2B),
        };
    }

    public void SetColour(EditTool tool, Color colour) => Colours[ColourKey(tool)] = colour.ToString();

    private static EditTool ColourKey(EditTool tool) => tool is EditTool.Highlighter or EditTool.Hide ? tool : EditTool.Arrow;
}
