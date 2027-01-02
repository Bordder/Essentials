using System.Text.Json.Nodes;
using System.Windows;
using Essentials.Core;
using Essentials.Core.Backup;
using Essentials.Tools.Archives.Engine;

namespace Essentials.Tools.Archives;

public sealed class ArchivesTool : ITool, IToolCommands, IBackUp
{
    private const string ExtractHere = "extract-here", Open = "open", ZipNow = "zip-now", Compress = "compress";

    private IToolContext _context = null!;
    private ArchivesModel _model = null!;

    public string Id => "archives";

    public void Start(IToolContext context)
    {
        _context = context;
        _model = new ArchivesModel(context.Settings, context.Log);
        _model.AskPassword = (name, wrong) => PasswordWindow.Ask(Application.Current.MainWindow, name, wrong);
    }

    public object CreateView() => new ArchivesView(_model, this);

    public void Stop() => _model.Close();

    // ---- The right-click menu ----

    public bool IsInExplorer
    {
        get => _context.ExplorerMenu.IsOn;
        set
        {
            try
            {
                if (!value) _context.ExplorerMenu.Remove();
                else _context.ExplorerMenu.Set("Archives",
                    new ExplorerMenuItem(ExtractHere, "Extract here", ArchivesModel.ArchiveEndings),
                    new ExplorerMenuItem(Open, "Open in Essentials", ArchivesModel.ArchiveEndings),
                    new ExplorerMenuItem(ZipNow, "Compress to ZIP", ExplorerMenuLayout.AnyFile, ExplorerMenuLayout.Folder),
                    new ExplorerMenuItem(Compress, "Compress with options", ExplorerMenuLayout.AnyFile, ExplorerMenuLayout.Folder));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _context.Log("Could not change the right-click menu", error);
                _model.Say("Windows didn't allow the right-click menu to be changed.", problem: true);
            }
        }
    }

    public IReadOnlyList<string> ThisPcOnly => [nameof(ArchivesSettings.Recent)];

    public JsonNode BackUp() => JsonValue.Create(IsInExplorer);

    public string? Restore(JsonNode saved)
    {
        // Set again even when it is on, so that the entries match the restored settings.
        var wanted = (bool)saved;
        if (wanted || IsInExplorer) IsInExplorer = wanted;
        return IsInExplorer == wanted ? null : "The right-click entries of Archives couldn't be changed.";
    }

    public void Run(string action, IReadOnlyList<string> files)
    {
        if (files.Count == 0) { _context.OpenPage(); return; }
        switch (action)
        {
            case ExtractHere: _ = new JobWindow(_context.Log).ExtractHere(FirstParts(files)); break;
            case ZipNow: _ = new JobWindow(_context.Log).Zip(files); break;
            case Open when !_model.IsBusy: _context.OpenPage(); _ = _model.OpenArchive(files[0]); break;
            case Compress: _context.OpenPage(); _model.StartCompress(files); break;
            default: _context.OpenPage(); break;
        }
    }

    /// <summary>Somebody who selects all five parts of a set wants it extracted once, not five times.</summary>
    public static IReadOnlyList<string> FirstParts(IReadOnlyList<string> files) =>
    [
        .. files.Select(file =>
        {
            try { return ArchiveFile.FirstVolume(file); }
            catch (ArchiveException) { return file; } // the job itself explains what is missing
        }).Distinct(StringComparer.OrdinalIgnoreCase),
    ];
}
