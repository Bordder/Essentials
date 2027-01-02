using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Essentials.Core.Backup;

/// <summary>
/// Writes the person's own folders as names, such as "&lt;folder:Videos&gt;\Essentials", because another PC can have
/// another user name or keep them elsewhere. Windows allows no angle brackets in paths, so the names are never mistaken for one.
/// </summary>
public sealed partial class UserFolders
{
    private readonly (string Name, string Path)[] _folders;

    public UserFolders(IEnumerable<KeyValuePair<string, string>> folders) =>
        // The longest first, so that Videos wins from the profile folder it is in.
        _folders = [.. folders.Select(f => (f.Key, f.Value.TrimEnd('\\'))).Where(f => f.Item2.Length > 3).OrderByDescending(f => f.Item2.Length)];

    public static UserFolders OfThisPc() => new(new[]
    {
        Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
        Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory,
        Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.UserProfile,
    }.Select(f => KeyValuePair.Create(f.ToString(), Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify))));

    public JsonNode ToNames(JsonNode node) => Map(node, ToNames)!;
    public JsonNode ToPaths(JsonNode node) => Map(node, ToPaths)!;

    /// <summary>Also finds a path inside a longer text, such as the arguments of a shortcut.</summary>
    private string ToNames(string text)
    {
        foreach (var (name, path) in _folders)
            for (var at = 0; (at = text.IndexOf(path, at, StringComparison.OrdinalIgnoreCase)) >= 0;)
            {
                var end = at + path.Length;
                // C:\Users\Al is not the start of C:\Users\Alex.
                var isWhole = (end == text.Length || text[end] is '\\' or '"' or '|' or ';') && (at == 0 || !char.IsLetterOrDigit(text[at - 1]));
                var written = isWhole ? $"<folder:{name}>" : path;
                text = text[..at] + (isWhole ? written : text[at..end]) + text[end..];
                at += written.Length;
            }
        return text;
    }

    private string ToPaths(string text) => NamePattern().Replace(text, match =>
        _folders.FirstOrDefault(f => f.Name == match.Groups[1].Value).Path ?? match.Value);

    private static JsonNode? Map(JsonNode? node, Func<string, string> change) => node switch
    {
        JsonObject values => new JsonObject(values.Select(v => KeyValuePair.Create(change(v.Key), Map(v.Value, change)))),
        JsonArray items => new JsonArray([.. items.Select(item => Map(item, change))]),
        JsonValue value when value.TryGetValue<string>(out var text) => JsonValue.Create(change(text)),
        _ => node?.DeepClone(),
    };

    [GeneratedRegex("<folder:([A-Za-z]+)>")]
    private static partial Regex NamePattern();
}
