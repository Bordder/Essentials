using Essentials.FileIndex;

namespace Essentials.FileIndex.Tests;

/// <summary>A real folder on disk that stands in for a drive.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("fileindex").FullName;

    public string At(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string Write(string relative, int size = 1)
    {
        var path = At(relative.Split('/'));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    public string[] Disk() => [.. Directory.EnumerateFileSystemEntries(Path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Order(StringComparer.Ordinal)];

    public static string[] Listed(VolumeIndex index) =>
        [.. FileSearch.Run([index], Query.Parse("", DateTime.Now), new SearchOptions { Limit = 1_000_000 }, default).Items.Select(i => i.Path).Order(StringComparer.Ordinal)];

    public void Dispose() => Directory.Delete(Path, true);
}
