using System.IO;

namespace Essentials.App;

/// <summary>A small text log beside the settings. It never leaves the computer.</summary>
public sealed class AppLog(string path)
{
    private const long MaxBytes = 1_000_000;
    private readonly Lock _lock = new();

    public void Write(string source, string message, Exception? error = null)
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{source}] {message}{(error is null ? "" : $"{Environment.NewLine}{error}")}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A log that cannot be written must not take the app down.
            }
        }
    }
}
