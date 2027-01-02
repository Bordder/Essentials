using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Essentials.Core.Updates;

namespace Essentials.Core.Backup;

/// <summary>A backup that cannot be made or used. The message is for the person.</summary>
public sealed class BackupException(string message, Exception? inner = null) : Exception(message, inner);

/// <param name="Settings">The tool's settings.json, or null when it had none and so used its defaults.</param>
/// <param name="Outside">What <see cref="IBackUp.BackUp"/> gave.</param>
public sealed record ToolBackup(JsonObject? Settings, JsonNode? Outside = null);

/// <summary>
/// The whole setup as one readable JSON file. It copies every settings.json as it is, so a new setting or a new tool
/// is in it without a change here.
/// </summary>
public sealed record SettingsBackup(string Version, DateTimeOffset Made, bool StartWithWindows, JsonObject? App, IReadOnlyDictionary<string, ToolBackup> Tools)
{
    private const int Format = 1;
    private const long MaxBytes = 20_000_000;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // it is a file, not a web page
    };

    private sealed record Contents(int EssentialsBackup, SettingsBackup Backup);

    private static string FileOf(string dataRoot, string? toolId) =>
        toolId is null ? Path.Combine(dataRoot, "settings.json") : Path.Combine(dataRoot, "tools", toolId, "settings.json");

    /// <summary>Reads the settings as they are on disk now.</summary>
    /// <param name="problem">Receives a sentence for each tool whose part outside settings.json is missing from the backup.</param>
    public static SettingsBackup Collect(string dataRoot, IEnumerable<ITool> tools, IReadOnlySet<ITool> running, string version,
        bool startWithWindows, UserFolders folders, Action<ITool, Exception> problem)
    {
        var saved = new Dictionary<string, ToolBackup>();
        foreach (var tool in tools)
        {
            var settings = ReadSettings(dataRoot, tool.Id);
            JsonNode? outside = null;
            if (tool is IBackUp extra)
            {
                foreach (var name in extra.ThisPcOnly) settings?.Remove(name);
                try { outside = running.Contains(tool) ? extra.BackUp() : null; }
                catch (Exception error) { problem(tool, error); }
            }
            saved[tool.Id] = new(Named(settings), outside is null ? null : folders.ToNames(outside));
        }
        return new(version, DateTimeOffset.Now, startWithWindows, Named(ReadSettings(dataRoot, null)), saved);

        JsonObject? Named(JsonObject? settings) => settings is null ? null : (JsonObject)folders.ToNames(settings);
    }

    public void Write(string path) => WriteSafely(path, JsonSerializer.Serialize(new Contents(Format, this), Options));

    /// <summary>Checks the whole file, so that a restore never starts with one that can't be used.</summary>
    public static SettingsBackup Read(string path, AppVersion current)
    {
        const string notOurs = "That file isn't an Essentials backup, or it is damaged. Nothing was changed.";
        try
        {
            if (new FileInfo(path).Length > MaxBytes) throw new BackupException(notOurs);
            var contents = JsonSerializer.Deserialize<Contents>(File.ReadAllText(path), Options);
            if (contents is not { EssentialsBackup: > 0, Backup: { Tools: not null } backup }
                || backup.Tools.Values.Any(tool => tool is null) || !AppVersion.TryParse(backup.Version, out var version))
                throw new BackupException(notOurs);
            // An older app would not understand every choice and would drop a whole tool's settings because of one.
            if (contents.EssentialsBackup > Format || version.CompareTo(current) > 0)
                throw new BackupException($"That backup was made with Essentials {version}, and this is {current}. Update Essentials first, then restore it.");
            return backup;
        }
        catch (JsonException error) { throw new BackupException(notOurs, error); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new BackupException($"That file couldn't be opened: {error.Message}", error);
        }
    }

    /// <summary>
    /// Puts the settings files in place. Call it while no tool is running, because a running one would write its own over them.
    /// Tools that the backup does not know keep what they have.
    /// </summary>
    public void Apply(string dataRoot, IEnumerable<ITool> tools, UserFolders folders)
    {
        // Everything is worked out before the first file changes.
        var files = new List<(string Path, JsonObject? Settings)> { (FileOf(dataRoot, null), App) };
        foreach (var tool in tools)
        {
            if (!Tools.TryGetValue(tool.Id, out var saved)) continue;
            var settings = (JsonObject?)saved.Settings?.DeepClone();
            if (tool is IBackUp { ThisPcOnly: { Count: > 0 } names })
            {
                foreach (var name in names) settings?.Remove(name);
                if (TryReadSettings(dataRoot, tool.Id) is { } now)
                    foreach (var name in names)
                        if (now.TryGetPropertyValue(name, out var value)) (settings ??= [])[name] = value?.DeepClone();
            }
            files.Add((FileOf(dataRoot, tool.Id), settings));
        }
        foreach (var (path, settings) in files)
        {
            if (settings is not null) WriteSafely(path, folders.ToPaths(settings).ToJsonString(Options));
            else if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Hands the rest to the tools, which have started with the restored settings. Returns what went wrong.</summary>
    public IReadOnlyList<string> RestoreOutside(IEnumerable<ITool> running, UserFolders folders, Action<ITool, Exception> log)
    {
        var problems = new List<string>();
        foreach (var tool in running)
        {
            if (tool is not IBackUp extra || !Tools.TryGetValue(tool.Id, out var saved) || saved.Outside is null) continue;
            try
            {
                if (extra.Restore(folders.ToPaths(saved.Outside)) is { } problem) problems.Add(problem);
            }
            catch (Exception error)
            {
                log(tool, error);
                problems.Add($"Part of {NameOf(tool)} couldn't be restored.");
            }
        }
        return problems;
    }

    public static string NameOf(ITool tool) => ToolCatalog.All.FirstOrDefault(info => info.Id == tool.Id)?.Name ?? tool.Id;

    private static JsonObject? ReadSettings(string dataRoot, string? toolId)
    {
        var path = FileOf(dataRoot, toolId);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<JsonObject>(File.ReadAllText(path), Options); }
        catch (JsonException error) { throw new BackupException($"This settings file is damaged, so there is no backup: {path}", error); }
    }

    private static JsonObject? TryReadSettings(string dataRoot, string toolId)
    {
        try { return ReadSettings(dataRoot, toolId); }
        catch (BackupException) { return null; }
    }

    private static void WriteSafely(string path, string text)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, path, overwrite: true);
    }
}
