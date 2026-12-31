namespace Essentials.Core;

/// <summary>
/// Joins commands that arrive close together. Explorer can launch the app once for every selected
/// file, and the tool should see one job with many files rather than many jobs.
/// </summary>
public sealed class CommandBatcher(TimeSpan quietTime, Action<ToolCommand> run) : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Tool, string Action), Batch> _batches = [];

    public void Add(ToolCommand command)
    {
        lock (_lock)
        {
            var key = (command.ToolId, command.Action);
            if (!_batches.TryGetValue(key, out var batch))
            {
                batch = new Batch();
                batch.Timer = new Timer(_ => Finish(key, batch));
                _batches[key] = batch;
            }
            foreach (var file in command.Files)
                if (batch.Seen.Add(file)) batch.Files.Add(file);
            batch.LastAdded = Environment.TickCount64;
            batch.Timer!.Change(quietTime, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var batch in _batches.Values) batch.Timer!.Dispose();
            _batches.Clear();
        }
    }

    private void Finish((string Tool, string Action) key, Batch batch)
    {
        lock (_lock)
        {
            if (!_batches.TryGetValue(key, out var current) || current != batch) return;

            // The timer may have fired just as another file arrived. Wait for the new quiet period.
            var remaining = quietTime.TotalMilliseconds - (Environment.TickCount64 - batch.LastAdded);
            if (remaining > 20)
            {
                batch.Timer!.Change(TimeSpan.FromMilliseconds(remaining), Timeout.InfiniteTimeSpan);
                return;
            }
            _batches.Remove(key);
            batch.Timer!.Dispose();
        }
        run(new ToolCommand(key.Tool, key.Action, [.. batch.Files]));
    }

    private sealed class Batch
    {
        public Timer? Timer;
        public long LastAdded;
        public readonly List<string> Files = [];
        public readonly HashSet<string> Seen = new(StringComparer.OrdinalIgnoreCase);
    }
}
