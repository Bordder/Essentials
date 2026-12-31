using System.IO.Compression;
using Essentials.FileIndex;

namespace Essentials.FileIndex.Tests;

public class NtfsTests
{
    private static readonly char S = Path.DirectorySeparatorChar;

    private static MemoryStream Image(string name)
    {
        using var packed = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", name + ".img.gz")), CompressionMode.Decompress);
        var image = new MemoryStream();
        packed.CopyTo(image);
        return image;
    }

    /// <summary>Name, size (-1 for a folder) and modified time of everything, the way the driver listed it.</summary>
    internal static string[] Listing(VolumeIndex index)
    {
        var result = FileSearch.Run([index], Query.Parse("", DateTime.Now), new SearchOptions { Limit = 10_000_000 }, default);
        return [.. result.Items.Select(i => $"{i.Path[index.Root.Length..].Replace(S, '/')}\t{(i.IsFolder ? -1 : i.Size)}\t{(i.Modified is { } m ? FileTimes.ToSeconds(m) : 0)}")
            .Order(StringComparer.Ordinal)];
    }

    [Theory]
    [InlineData("small")] // 4 KB clusters
    [InlineData("c512")]  // clusters smaller than a file record, so records cross cluster edges
    public void Reads_a_real_drive_exactly_like_the_driver_does(string name)
    {
        var expected = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Data", name + ".img.txt")).Order(StringComparer.Ordinal);
        var index = NtfsTable.Read(Image(name), $"X:{S}", null, default);
        Assert.Equal(expected, Listing(index));
        Assert.True(index.Find($"X:{S}docs{S}sub1") > 0);
    }

    [Fact]
    public void Refuses_a_drive_that_is_not_ntfs() =>
        Assert.ThrowsAny<IOException>(() => NtfsTable.Read(new MemoryStream(new byte[1 << 20]), $"X:{S}", null, default));

    [Fact]
    public void Damaged_drives_give_an_error_or_a_partial_list_but_never_crash()
    {
        var image = Image("small").ToArray();
        var random = new Random(5);
        for (var round = 0; round < 150; round++)
        {
            var copy = image.ToArray();
            // Half the damage goes to the start of the file table, which starts at 16 KB on this image.
            for (var i = 0; i < 40; i++) copy[random.Next(round % 2 == 0 ? copy.Length : 60_000)] = (byte)random.Next(256);
            if (round % 2 == 1) image.AsSpan(0, 512).CopyTo(copy);
            try { Listing(NtfsTable.Read(new MemoryStream(copy), $"X:{S}", null, default)); }
            catch (IOException) { }
        }
    }
}
