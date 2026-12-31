using Essentials.FileIndex;

namespace Essentials.FileIndex.Tests;

public class FastScanMessageTests
{
    [Fact]
    public void Carries_results_and_problems_in_turn()
    {
        var index = new VolumeIndex($"C:{Path.DirectorySeparatorChar}");
        index.Add(0, "a.txt", 3, 0, EntryFlags.None);
        var pipe = new MemoryStream();
        FastScanMessage.Write(pipe, 'C', index, "");
        FastScanMessage.Write(pipe, 'D', null, "This drive is not NTFS.");
        pipe.Position = 0;
        var first = FastScanMessage.Read(pipe);
        Assert.Equal(('C', 1), (first.Letter, first.Index!.Count));
        Assert.Equal(('D', null, "This drive is not NTFS."), FastScanMessage.Read(pipe));
    }
}
