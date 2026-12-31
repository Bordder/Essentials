using System.Text.Json;
using System.Text.Json.Serialization;

namespace Essentials.Core;

/// <summary>Loads and saves one settings object as a readable JSON file.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Returns the saved settings, or defaults when there are none. A damaged file is kept
    /// beside the original with a .bad ending, so nothing the person set up is silently lost.
    /// </summary>
    public T Load<T>() where T : class, new()
    {
        if (!File.Exists(path)) return new T();
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
        }
        catch (JsonException)
        {
            File.Move(path, path + ".bad", overwrite: true);
            return new T();
        }
    }

    /// <summary>Writes to a temporary file first, so a crash cannot leave a half-written file.</summary>
    public void Save<T>(T settings) where T : class
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
        File.Move(temporary, path, overwrite: true);
    }
}
