namespace Essentials.Core;

/// <summary>One right-click entry.</summary>
/// <param name="Action">Passed to <see cref="IToolCommands.Run"/>. Letters, digits and dashes only.</param>
/// <param name="AppliesTo">File endings such as ".jpg", or <see cref="ExplorerMenuLayout.AnyFile"/> or <see cref="ExplorerMenuLayout.Folder"/>.</param>
public sealed record ExplorerMenuItem(string Action, string Text, params string[] AppliesTo);

/// <summary>The tool's entries in Explorer's right-click menu, for the current user only.</summary>
public interface IExplorerMenu
{
    bool IsOn { get; }

    /// <summary>
    /// Replaces this tool's entries. When several apply to the same file they go in a submenu
    /// called <paramref name="title"/>. Do this when the person switches it on, not by default.
    /// </summary>
    void Set(string title, params ExplorerMenuItem[] items);

    void Remove();
}

/// <summary>Works out the registry keys, without touching the registry.</summary>
public static class ExplorerMenuLayout
{
    public const string AnyFile = "*";
    public const string Folder = "folder";
    private const string Prefix = "Essentials.";

    public sealed record Value(string Key, string Name, string Data);

    public static IReadOnlyList<Value> Build(string toolId, string title, IReadOnlyList<ExplorerMenuItem> items, string icon, Guid handler)
    {
        foreach (var item in items)
            if (item.Action.Length == 0 || !item.Action.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                throw new ArgumentException($"'{item.Action}' may only contain letters, digits and dashes.");

        var values = new List<Value>();
        foreach (var target in items.SelectMany(i => i.AppliesTo).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var shell = Root(target) + @"\shell\";
            var matching = items.Where(i => i.AppliesTo.Contains(target, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (matching.Length == 1)
            {
                AddItem(shell + VerbName(toolId, matching[0].Action), matching[0].Text);
                continue;
            }

            var parent = shell + Prefix + toolId;
            values.Add(new(parent, "MUIVerb", title));
            values.Add(new(parent, "Icon", icon));
            values.Add(new(parent, "MultiSelectModel", "Player"));
            values.Add(new(parent, "SubCommands", ""));
            // Windows sorts these by key name, so the number keeps the tool's own order.
            for (var i = 0; i < matching.Length; i++)
                AddItem($@"{parent}\shell\{i:00}.{VerbName(toolId, matching[i].Action)}", matching[i].Text);
        }
        return values;

        void AddItem(string key, string text)
        {
            values.Add(new(key, "MUIVerb", text));
            values.Add(new(key, "Icon", icon));
            // With a COM handler, "Player" means one call for the whole selection, with no size limit.
            values.Add(new(key, "MultiSelectModel", "Player"));
            values.Add(new(key + @"\command", "DelegateExecute", handler.ToString("B")));
        }
    }

    /// <summary>The keys to delete when the entries go: one for each file type.</summary>
    public static IReadOnlyList<string> TopKeys(IEnumerable<Value> values) =>
    [
        .. values.Select(v => v.Key).Select(key =>
        {
            var start = key.IndexOf(@"\shell\", StringComparison.Ordinal) + @"\shell\".Length;
            var end = key.IndexOf('\\', start);
            return end < 0 ? key : key[..end];
        }).Distinct(),
    ];

    /// <summary>Reads the tool and action back from the name that Explorer passes.</summary>
    public static bool TryReadVerb(string? verb, out string toolId, out string action)
    {
        toolId = action = "";
        var start = verb?.IndexOf(Prefix, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (start < 0) return false;
        var parts = verb![(start + Prefix.Length)..].Split('.');
        if (parts.Length != 2 || parts.Any(p => p.Length == 0)) return false;
        (toolId, action) = (parts[0], parts[1]);
        return true;
    }

    private static string VerbName(string toolId, string action) => $"{Prefix}{toolId}.{action}";

    private static string Root(string target) => target switch
    {
        AnyFile => "*",
        Folder => "Directory",
        ['.', _, ..] when !target.Contains('\\') => $@"SystemFileAssociations\{target}",
        _ => throw new ArgumentException($"'{target}' is not a file ending, AnyFile or Folder."),
    };
}
