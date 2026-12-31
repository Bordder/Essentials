using System.Collections.Concurrent;
using Essentials.Tools.VolumeMixer;
using Essentials.Tools.VolumeMixer.Audio;

public class AudioWorkerTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public void Nothing_is_read_until_someone_watches_and_after_they_stop()
    {
        var audio = new Recorder();
        using var worker = new AudioWorker(() => audio, run => run(), (_, _) => { });
        var updates = 0;
        worker.Updated += _ => Interlocked.Increment(ref updates);

        Thread.Sleep(150);
        Assert.Equal(0, audio.Reads);

        worker.Watch(true);
        Assert.True(SpinWait.SpinUntil(() => updates > 3, Patience));

        worker.Watch(false);
        Thread.Sleep(150);
        var reads = audio.Reads;
        Thread.Sleep(200);
        Assert.Equal(reads, audio.Reads);
    }

    [Fact]
    public void Changes_run_in_order_on_one_thread()
    {
        var audio = new Recorder();
        using (var worker = new AudioWorker(() => audio, run => run(), (_, _) => { }))
            for (var i = 0; i < 200; i++)
            {
                var volume = i;
                worker.Do(a => a.SetAppVolume("a", volume), Assert.Fail);
            }
        Assert.Equal(Enumerable.Range(0, 200).Select(i => (float)i), audio.Volumes);
        Assert.Single(audio.Threads.Distinct());
        Assert.True(audio.Disposed);
    }

    [Fact]
    public void A_busy_screen_is_not_flooded()
    {
        var waiting = new ConcurrentQueue<Action>();
        using var worker = new AudioWorker(() => new Recorder(), waiting.Enqueue, (_, _) => { });
        worker.Watch(true);
        Thread.Sleep(400);
        Assert.Single(waiting);
    }

    [Fact]
    public void A_lost_audio_service_is_reported_and_then_recovered()
    {
        var created = 0;
        var snapshots = new ConcurrentQueue<Snapshot>();
        using var worker = new AudioWorker(() => new Recorder { Broken = ++created == 1 }, run => run(), (_, _) => { });
        worker.Updated += snapshots.Enqueue;
        worker.Watch(true);
        Assert.True(SpinWait.SpinUntil(() => snapshots.Any(s => s.Problem is null), Patience));
        Assert.Contains("0x", snapshots.First().Problem);
    }

    [Fact]
    public void A_failed_change_reaches_the_person_in_words()
    {
        var said = new BlockingCollection<string>();
        using var worker = new AudioWorker(() => new Recorder(), run => run(), (_, _) => { });
        worker.Do(_ => throw new AudioException("That app has closed."), said.Add);
        Assert.True(said.TryTake(out var message, Patience));
        Assert.Equal("That app has closed.", message);
    }

    private sealed class Recorder : IAudio
    {
        public int Reads;
        public bool Broken, Disposed;
        public List<float> Volumes { get; } = [];
        public ConcurrentBag<int> Threads { get; } = [];

        public void Refresh() { if (Broken) throw new InvalidOperationException(); }
        public Snapshot Read() { Interlocked.Increment(ref Reads); return new([], [], true); }
        public void SetAppVolume(string appKey, float volume) { Volumes.Add(volume); Threads.Add(Environment.CurrentManagedThreadId); }
        public void SetDeviceVolume(string deviceId, float volume) { }
        public void SetDeviceMuted(string deviceId, bool muted) { }
        public void MakeDefault(string deviceId) { }
        public void SetAppMuted(string appKey, bool muted) { }
        public void SetAppDevice(string appKey, string? deviceId) { }
        public AppIdentity Identify(uint processId) => new("", "");
        public void Dispose() => Disposed = true;
    }
}
