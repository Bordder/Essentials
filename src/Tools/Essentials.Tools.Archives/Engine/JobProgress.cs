namespace Essentials.Tools.Archives.Engine;

/// <summary>Written by the worker thread and read by the window on a timer, so it needs no events.</summary>
public sealed class JobProgress
{
    private long _total, _done;
    private volatile string _file = "";

    public long Total { get => Interlocked.Read(ref _total); set => Interlocked.Exchange(ref _total, value); }
    public long Done { get => Interlocked.Read(ref _done); set => Interlocked.Exchange(ref _done, value); }
    public string File { get => _file; set => _file = value; }

    /// <summary>From 0 to 1.</summary>
    public double Fraction => Total > 0 ? Math.Clamp((double)Done / Total, 0, 1) : 0;
}
