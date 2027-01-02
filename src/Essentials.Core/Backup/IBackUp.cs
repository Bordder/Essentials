using System.Text.Json.Nodes;

namespace Essentials.Core.Backup;

/// <summary>
/// Implement this beside <see cref="ITool"/> only when settings.json is not the whole story. Everything saved through
/// <see cref="IToolContext.Settings"/> is in the backup already.
/// </summary>
public interface IBackUp
{
    /// <summary>
    /// Top-level names in settings.json that mean nothing on another PC, such as a device id. They are left out of
    /// the backup, and a restore keeps the ones that are there.
    /// </summary>
    IReadOnlyList<string> ThisPcOnly => [];

    /// <summary>What the person set up outside settings.json, such as a Windows setting. Null when there is nothing to add.</summary>
    JsonNode? BackUp() => null;

    /// <summary>
    /// Called on the running tool once its restored settings.json is loaded, with what <see cref="BackUp"/> returned.
    /// Returns null, or a sentence for the person about what did not work.
    /// </summary>
    string? Restore(JsonNode saved) => null;
}
