using Essentials.FileIndex;

namespace Essentials.FileIndex.Tests;

public class VolumeIndexTests
{
    private static readonly char S = Path.DirectorySeparatorChar;
    private static readonly string Root = $"C:{S}";

    private static (VolumeIndex Index, int Docs, int Report) Sample()
    {
        var index = new VolumeIndex(Root);
        var docs = index.Add(0, "Docs", 0, 10, EntryFlags.Folder);
        var report = index.Add(docs, "Report.pdf", 500, 20, EntryFlags.None);
        return (index, docs, report);
    }

    [Fact]
    public void One_new_file_does_not_double_a_large_index()
    {
        var index = new VolumeIndex(Root);
        for (var i = 0; i < 300_000; i++) index.Add(0, $"file number {i}.txt", 1, 1, EntryFlags.None);
        var saved = new MemoryStream();
        index.Save(saved, default);
        saved.Position = 0;
        var loaded = VolumeIndex.Load(saved, out _);
        var before = GC.GetAllocatedBytesForCurrentThread();
        loaded.Add(0, "one more", 1, 1, EntryFlags.None);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000);
    }

    [Fact]
    public void Builds_paths_from_parents()
    {
        var (index, docs, report) = Sample();
        Assert.Equal(Root, index.PathOf(0));
        Assert.Equal($"{Root}Docs", index.PathOf(docs));
        Assert.Equal($"{Root}Docs{S}Report.pdf", index.PathOf(report));
    }

    [Fact]
    public void Finds_a_path_whatever_its_case()
    {
        var (index, _, report) = Sample();
        Assert.Equal(report, index.Find($"{Root}docs{S}REPORT.PDF"));
        Assert.Equal(-1, index.Find($"{Root}docs{S}other.pdf"));
        Assert.Equal(0, index.Find(Root));
    }

    [Fact]
    public void Folder_sizes_follow_their_contents()
    {
        var (index, docs, report) = Sample();
        index.Add(docs, "b.txt", 40, 0, EntryFlags.None);
        Assert.Equal(540, index.SizeOf(docs));
        Assert.Equal(540, index.SizeOf(0));
        index.Remove(report);
        Assert.Equal(40, index.SizeOf(docs));
        index.Remove(docs);
        Assert.Equal(0, index.SizeOf(0));
    }

    [Fact]
    public void Removing_a_folder_removes_everything_in_it()
    {
        var (index, docs, _) = Sample();
        Assert.Equal(2, index.Count);
        index.Remove(docs);
        index.Sweep();
        Assert.Equal(0, index.Count);
        Assert.Equal(-1, index.Find($"{Root}Docs{S}Report.pdf"));
    }

    [Fact]
    public void Stays_correct_through_many_adds_and_removes()
    {
        var index = new VolumeIndex(Root);
        var folder = index.Add(0, "f", 0, 0, EntryFlags.Folder);
        for (var i = 0; i < 60_000; i++)
        {
            var entry = index.Add(folder, $"file{i}.txt", 1, 0, EntryFlags.None);
            if (i % 3 != 0) index.Remove(entry);
        }
        index.Sweep();
        Assert.Equal(20_001, index.Count);
        Assert.Equal(20_000, index.SizeOf(0));
        Assert.True(index.Find($"{Root}f{S}file3.txt") > 0);
        Assert.Equal(-1, index.Find($"{Root}f{S}file4.txt"));
        Assert.Equal($"{Root}f{S}file59997.txt", index.PathOf(index.Find($"{Root}f{S}file59997.txt")));
    }

    [Fact]
    public void Saves_and_loads_without_deleted_entries()
    {
        var (index, docs, report) = Sample();
        index.Add(docs, "Größe 日本.txt", 7, 30, EntryFlags.Hidden);
        index.Remove(report);
        using var file = new MemoryStream();
        index.Save(file, new JournalPosition(42, 99));
        file.Position = 0;
        var loaded = VolumeIndex.Load(file, out var journal);
        Assert.Equal(new JournalPosition(42, 99), journal);
        Assert.Equal(Root, loaded.Root);
        Assert.Equal(2, loaded.Count);
        Assert.Equal(7, loaded.SizeOf(loaded.Find($"{Root}Docs")));
        Assert.True(loaded.Find($"{Root}Docs{S}Größe 日本.txt") > 0);
        Assert.Equal(-1, loaded.Find($"{Root}Docs{S}Report.pdf"));
    }

    private sealed class ReadSizes(byte[] data) : MemoryStream(data)
    {
        public int Largest;
        public override int Read(Span<byte> buffer) { Largest = Math.Max(Largest, buffer.Length); return base.Read(buffer); }
    }

    [Fact]
    public void Loads_in_small_pieces()
    {
        // A pipe borrows an array as large as what is asked for, and .NET keeps it: 128 MB after a fast scan.
        var (index, docs, _) = Sample();
        for (var i = 0; i < 300_000; i++) index.Add(docs, $"file{i}.txt", i, 1, EntryFlags.None);
        using var file = new MemoryStream();
        index.Save(file, default);
        var pipe = new ReadSizes(file.ToArray());
        Assert.Equal(index.Count, VolumeIndex.Load(pipe, out _).Count);
        Assert.InRange(pipe.Largest, 1, 1 << 20);
    }

    [Fact]
    public void Rejects_a_damaged_file()
    {
        var (index, _, _) = Sample();
        using var file = new MemoryStream();
        index.Save(file, default);
        var bytes = file.ToArray();
        for (var length = 0; length < bytes.Length; length++)
            Assert.ThrowsAny<IOException>(() => VolumeIndex.Load(new MemoryStream(bytes, 0, length), out _));
        // Any flipped byte must either load safely or be refused. It must never crash a later search.
        for (var i = 0; i < bytes.Length; i++)
        {
            var copy = bytes.ToArray();
            copy[i] ^= 0xFF;
            Assert.ThrowsAny<IOException>(() => VolumeIndex.Load(new MemoryStream(copy), out _));
        }
    }
}
