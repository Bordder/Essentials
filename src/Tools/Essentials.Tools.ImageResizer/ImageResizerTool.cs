using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using Essentials.Core;
using Essentials.Core.Backup;
using Essentials.ImageResizer;

namespace Essentials.Tools.ImageResizer;

public sealed class ImageResizerTool : ITool, IToolCommands, IBackUp
{
    private const string MenuTitle = "Resize pictures";

    private readonly PictureResizer _resizer = new(RecycleBin.Send);
    private readonly List<ResizeWindow> _windows = [];
    private IToolContext _context = null!;
    private ResizerSettings? _settings;

    public string Id => "image-resizer";

    public void Start(IToolContext context) => _context = context;

    public object CreateView() => new ResizerView(NewModel(), this);

    public void Stop()
    {
        foreach (var window in _windows.ToArray()) window.Close();
    }

    /// <summary>A click in Explorer. It opens its own small window, so the app itself stays out of the way.</summary>
    public void Run(string action, IReadOnlyList<string> files)
    {
        var size = RightClickEntries.Find(Settings, action);
        var window = new ResizeWindow(NewModel(), files, size);
        _windows.Add(window);
        window.Closed += (_, _) => _windows.Remove(window);
        window.Show();
        window.Activate();
    }

    public bool RightClick
    {
        get => _context.ExplorerMenu.IsOn;
        set
        {
            try
            {
                if (value) _context.ExplorerMenu.Set(MenuTitle, RightClickEntries.For(Settings));
                else _context.ExplorerMenu.Remove();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _context.Log("Could not change the right-click menu", error);
                MessageBox.Show("Windows didn't allow the right-click menu to be changed.", "Image Resizer", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    public JsonNode BackUp() => JsonValue.Create(RightClick);

    public string? Restore(JsonNode saved)
    {
        // Set again even when it is on, so that the entries match the restored settings.
        var wanted = (bool)saved;
        if (wanted || RightClick) RightClick = wanted;
        return RightClick == wanted ? null : "The right-click entries of Image Resizer couldn't be changed.";
    }

    private ResizerSettings Settings => _settings ??= _context.Settings.Load<ResizerSettings>();

    private ResizerModel NewModel()
    {
        var model = new ResizerModel(Settings, Save, _resizer);
        model.Sizes.CollectionChanged += (_, _) =>
        {
            // The menu lists the sizes, so it has to follow them. Wait until the settings have them too.
            if (RightClick) Application.Current.Dispatcher.BeginInvoke(() => RightClick = true);
        };
        return model;
    }

    private void Save()
    {
        try { _context.Settings.Save(Settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _context.Log("Could not save settings", error); }
    }
}
