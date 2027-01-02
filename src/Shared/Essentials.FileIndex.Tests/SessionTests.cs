using System.Buffers.Binary;
using System.Text;
using Essentials.FileIndex;

namespace Essentials.FileIndex.Tests;

public sealed class SessionTests : IDisposable
{
    private readonly TempFolder _disk = new();
    private readonly TempFolder _data = new();
    private readonly FakeJournal _journal = new();

    public void Dispose() { _disk.Dispose(); _data.Dispose(); }

    private sealed class FakeJournal : IChangeJournal
    {
        public long Next = 100;
        public List<JournalPosition> Asked = [];
        public IReadOnlyList<Change>? Answer = [];
        public JournalPosition? Current(string root) => new JournalPosition(7, Next);
        public IReadOnlyList<Change>? Since(string root, JournalPosition position, CancellationToken stop) { Asked.Add(position); return Answer; }
    }

    private FileIndexService Service(IChangeJournal? journal = null, params string[] excluded)
    {
        var service = new FileIndexService(_data.Path, journal ?? _journal, (_, _) => { });
        service.Configure([_disk.Path], new Exclusions(excluded));
        return service;
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail($"Gave up waiting for: {what}");
    }

    private Task Matches(FileIndexService service, string what) => Until(() =>
        service.Sessions[0].State == DriveState.Ready && !service.Sessions[0].IsScanning && TempFolder.Listed(service.Sessions[0].Index!).SequenceEqual(_disk.Disk()), what);

    [Fact]
    public async Task Follows_changes_as_they_happen()
    {
        _disk.Write("a/one.txt");
        var service = Service();
        await Matches(service, "first scan");
        _disk.Write("a/two.txt");
        Directory.Move(_disk.At("a"), _disk.At("b"));
        await Matches(service, "live changes");
        File.Delete(_disk.At("b", "one.txt"));
        await Matches(service, "live delete");
        service.Stop(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Catches_up_from_the_journal_without_scanning_again()
    {
        _disk.Write("a/one.txt");
        var first = Service();
        await Matches(first, "first scan");
        first.Stop(TimeSpan.FromSeconds(5));

        // While the app is closed. The journal only tells about one of the two, which proves that nothing was scanned.
        var told = _disk.Write("a/told.txt");
        _disk.Write("a/untold.txt");
        _journal.Next = 200;
        _journal.Answer = [new Change(told, true)];
        var second = Service();
        await Until(() => second.Sessions[0].Index?.Find(told) > 0, "catching up");
        Assert.Equal(-1, second.Sessions[0].Index!.Find(_disk.At("a", "untold.txt")));
        Assert.Equal([new JournalPosition(7, 100)], _journal.Asked);
        second.Stop(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Scans_again_when_the_journal_cannot_say()
    {
        var first = Service();
        await Matches(first, "first scan");
        first.Stop(TimeSpan.FromSeconds(5));
        _disk.Write("new/file.txt");
        _journal.Answer = null;
        var second = Service();
        await Matches(second, "new scan");
        second.Stop(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Survives_a_damaged_saved_index()
    {
        _disk.Write("file.txt");
        var first = Service();
        await Matches(first, "first scan");
        first.Stop(TimeSpan.FromSeconds(5));
        var saved = Assert.Single(Directory.GetFiles(_data.Path));
        var bytes = File.ReadAllBytes(saved);
        bytes[60] ^= 1;
        File.WriteAllBytes(saved, bytes);
        var second = Service();
        await Matches(second, "scan after damage");
        second.Stop(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Changing_exclusions_takes_effect_both_ways()
    {
        _disk.Write("private/a.txt");
        var service = Service();
        await Matches(service, "first scan");
        service.Configure([_disk.Path], new Exclusions([_disk.At("private")]));
        await Until(() => TempFolder.Listed(service.Sessions[0].Index!).Length == 0, "exclusion");
        service.Configure([_disk.Path], Exclusions.None);
        await Matches(service, "no exclusion");
        service.Stop(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Takes_over_an_index_from_the_fast_reader_and_keeps_what_changed_meanwhile()
    {
        _disk.Write("a.txt");
        var service = Service();
        await Matches(service, "first scan");
        var session = service.Sessions[0];
        session.BeginReplace();
        var fast = new VolumeIndex(_disk.Path);
        FolderScan.Run(fast, 0, Exclusions.None, null, default);
        _disk.Write("during.txt");
        await Task.Delay(700);
        Assert.Equal(-1, session.Index!.Find(_disk.At("during.txt")));
        session.EndReplace(fast);
        await Matches(service, "takeover");
        Assert.Same(fast, session.Index);
        service.Stop(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Gives_the_memory_of_a_scan_back_to_Windows()
    {
        var service = Service();
        await Matches(service, "first scan");
        var session = service.Sessions[0];
        session.BeginReplace();
        var fast = new VolumeIndex(_disk.Path);
        for (var i = 0; i < 400_000; i++) fast.Add(0, $"a file with quite a long name {i}.txt", 1, 1, EntryFlags.None);
        fast.Trim();
        var before = GC.GetGCMemoryInfo(GCKind.FullBlocking).Index;
        session.EndReplace(fast);
        // .NET keeps freed memory for itself after an ordinary collection, so look at what it holds, not at what is in use.
        await Until(() => GC.GetGCMemoryInfo(GCKind.FullBlocking) is var memory && memory.Index > before && memory.TotalCommittedBytes - memory.HeapSizeBytes < 30 << 20, "the memory");
        GC.KeepAlive(fast);
        service.Stop(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Goes_on_the_normal_way_when_the_fast_reader_fails()
    {
        _disk.Write("a.txt");
        var service = Service();
        service.Sessions[0].BeginReplace();
        await Task.Delay(300);
        service.Sessions[0].EndReplace(null);
        await Matches(service, "normal scan");
        service.Stop(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Dropping_a_drive_deletes_its_saved_index()
    {
        var service = Service();
        await Matches(service, "first scan");
        await Until(() => Directory.GetFiles(_data.Path).Length == 1, "saving");
        service.Configure([], Exclusions.None);
        await Until(() => Directory.GetFiles(_data.Path).Length == 0, "deleting");
    }

    [Fact]
    public void Reads_journal_records()
    {
        byte[] buffer = [.. Record(5, "new.txt", 0x100), .. Record(9, "", 0x2), .. Record(6, "日本.txt", 0x2)];
        Assert.Equal([(5ul, "new.txt", true), (9ul, "", false), (6ul, "日本.txt", false)], JournalRecords.Read(buffer));
        for (var i = 0; i < buffer.Length; i++) JournalRecords.Read(buffer.AsSpan(0, i)); // cut short: no crash

        static byte[] Record(ulong folder, string name, uint reason)
        {
            var text = Encoding.Unicode.GetBytes(name);
            var record = new byte[(60 + text.Length + 7) / 8 * 8];
            BinaryPrimitives.WriteInt32LittleEndian(record, record.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4), 2);
            BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(16), folder);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(40), reason);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(56), (ushort)text.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(58), 60);
            text.CopyTo(record, 60);
            return record;
        }
    }
}
