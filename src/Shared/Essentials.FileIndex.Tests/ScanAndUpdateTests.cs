using Essentials.FileIndex;

namespace Essentials.FileIndex.Tests;

public sealed class ScanAndUpdateTests : IDisposable
{
    private readonly TempFolder _disk = new();

    public void Dispose() => _disk.Dispose();

    private VolumeIndex Scan(params string[] excluded)
    {
        var index = new VolumeIndex(_disk.Path);
        FolderScan.Run(index, 0, new Exclusions(excluded), null, default);
        return index;
    }

    private void Apply(VolumeIndex index, params (string Path, bool Structural)[] changes) =>
        IndexUpdater.Apply(index, changes.Select(c => new Change(c.Path, c.Structural)), Exclusions.None, default);

    [Fact]
    public void Scan_lists_exactly_what_is_on_disk()
    {
        for (var i = 0; i < 300; i++) _disk.Write($"a{i % 7}/b{i % 13}/file{i}.txt", i);
        Directory.CreateDirectory(_disk.At("empty"));
        var index = Scan();
        Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
        Assert.Equal(Enumerable.Range(0, 300).Sum(), index.SizeOf(0));
    }

    [Fact]
    public void Scan_does_not_follow_links_into_a_loop()
    {
        _disk.Write("real/file.txt");
        Directory.CreateSymbolicLink(_disk.At("real", "loop"), _disk.Path);
        Assert.Equal(3, TempFolder.Listed(Scan()).Length);
    }

    [Fact]
    public void Scan_leaves_out_excluded_folders()
    {
        _disk.Write("keep/a.txt");
        _disk.Write("skip/b.txt");
        _disk.Write("skipnot/c.txt");
        Assert.Equal(["keep", "a.txt", "skipnot", "c.txt"], TempFolder.Listed(Scan(_disk.At("skip"))).Select(p => Path.GetFileName(p)));
    }

    [Fact]
    public void Scan_can_be_stopped()
    {
        _disk.Write("a/b.txt");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FolderScan.Run(new VolumeIndex(_disk.Path), 0, Exclusions.None, null, stop.Token));
    }

    [Fact]
    public void Update_picks_up_new_changed_and_deleted_files()
    {
        var gone = _disk.Write("docs/gone.txt");
        var grown = _disk.Write("docs/grown.txt", 5);
        var index = Scan();
        File.Delete(gone);
        _disk.Write("docs/grown.txt", 50);
        var added = _disk.Write("docs/added.txt", 3);
        Apply(index, (gone, true), (grown, false), (added, true));
        Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
        Assert.Equal(53, index.SizeOf(0));
    }

    [Fact]
    public void Update_follows_a_renamed_folder()
    {
        _disk.Write("old/deep/a.txt", 9);
        var index = Scan();
        Directory.Move(_disk.At("old"), _disk.At("new"));
        Apply(index, (_disk.At("old"), true), (_disk.At("new"), true));
        Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
        Assert.Equal(9, index.SizeOf(0));
    }

    [Fact]
    public void Update_notices_that_a_folder_was_swapped_for_another()
    {
        _disk.Write("a/one.txt");
        _disk.Write("b/two.txt");
        var index = Scan();
        Directory.Delete(_disk.At("a"), true);
        Directory.Move(_disk.At("b"), _disk.At("a"));
        Apply(index, (_disk.At("a"), true), (_disk.At("b"), true));
        Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
    }

    [Fact]
    public void Update_finds_the_way_when_the_folder_itself_was_never_reported()
    {
        var index = Scan();
        var file = _disk.Write("x/y/z/file.txt");
        Apply(index, (file, true));
        Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
    }

    [Fact]
    public void Update_handles_a_file_replaced_by_a_folder_and_back()
    {
        _disk.Write("thing");
        var index = Scan();
        File.Delete(_disk.At("thing"));
        _disk.Write("thing/inside.txt");
        Apply(index, (_disk.At("thing"), true));
        Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
        Directory.Delete(_disk.At("thing"), true);
        _disk.Write("thing", 4);
        Apply(index, (_disk.At("thing"), true));
        Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
        Assert.Equal(4, index.SizeOf(0));
    }

    [Fact]
    public void Listing_a_folder_again_fixes_whatever_was_missed_directly_in_it()
    {
        _disk.Write("f/old.txt");
        _disk.Write("f/keep/k.txt");
        var index = Scan();
        File.Delete(_disk.At("f", "old.txt"));
        _disk.Write("f/new/n.txt");
        IndexUpdater.Apply(index, [new Change(_disk.At("f"), false, ListFolder: true)], Exclusions.None, default);
        Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
    }

    [Fact]
    public void Random_changes_never_leave_the_index_wrong()
    {
        var random = new Random(7);
        for (var i = 0; i < 40; i++) _disk.Write($"d{i % 4}/e{i % 3}/f{i}");
        var index = Scan();
        for (var round = 0; round < 60; round++)
        {
            var changes = new List<Change>();
            for (var n = 0; n < 5; n++)
            {
                var all = _disk.Disk();
                var pick = all.Length == 0 ? null : all[random.Next(all.Length)];
                switch (random.Next(4))
                {
                    case 0:
                        changes.Add(new Change(_disk.Write($"d{random.Next(4)}/e{random.Next(3)}/f{random.Next(99)}", random.Next(9)), true));
                        break;
                    case 1 when pick is not null:
                        if (Directory.Exists(pick)) Directory.Delete(pick, true); else File.Delete(pick);
                        changes.Add(new Change(pick, true));
                        break;
                    case 2 when pick is not null:
                        var target = _disk.At($"moved{random.Next(1000)}");
                        if (Path.Exists(target)) break;
                        if (Directory.Exists(pick)) Directory.Move(pick, target); else File.Move(pick, target);
                        changes.Add(new Change(pick, true));
                        changes.Add(new Change(target, true));
                        break;
                    case 3 when pick is not null && File.Exists(pick):
                        File.AppendAllText(pick, "more");
                        changes.Add(new Change(pick, false));
                        break;
                }
            }
            IndexUpdater.Apply(index, changes, Exclusions.None, default);
            Assert.Equal(_disk.Disk(), TempFolder.Listed(index));
            Assert.Equal(_disk.Disk().Where(File.Exists).Sum(f => new FileInfo(f).Length), index.SizeOf(0));
        }
    }
}
