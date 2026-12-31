using System.Windows.Threading;
using Essentials.Tools.Archives.Engine;

namespace Essentials.Tools.Archives;

/// <summary>One running piece of work, for the progress panel. Create it on the UI thread.</summary>
public sealed class Job : Observable
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly JobProgress _progress = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly System.Diagnostics.Stopwatch _clock = new();

    private Job(string title)
    {
        Title = title;
        _timer.Tick += (_, _) => Changed("");
    }

    public string Title { get; }
    public string File => _cancel.IsCancellationRequested ? "Stopping" : _progress.File;
    public double Percent => _progress.Fraction * 100;
    public bool IsUnknown => _progress.Total == 0;

    public string Detail
    {
        get
        {
            if (IsUnknown) return "";
            var text = $"{Percent:0}%   {Sizes.Format(_progress.Done)} of {Sizes.Format(_progress.Total)}";
            var fraction = _progress.Fraction;
            if (_clock.Elapsed.TotalSeconds < 3 || fraction is < 0.02 or >= 1) return text;
            var left = TimeSpan.FromSeconds(_clock.Elapsed.TotalSeconds * (1 - fraction) / fraction);
            return $"{text}   {(left.TotalMinutes >= 1 ? $"about {Math.Ceiling(left.TotalMinutes):0} min left" : $"about {Math.Max(1, left.TotalSeconds):0} s left")}";
        }
    }

    public void Cancel()
    {
        _cancel.Cancel();
        Changed(nameof(File));
    }

    /// <summary>
    /// Runs <paramref name="work"/> off the UI thread. When a password is needed it asks, and starts again with the answer.
    /// Returns default when the person cancels.
    /// </summary>
    public static async Task<T?> Run<T>(string title, Action<Job?> show, Func<bool, Task<string?>> askPassword,
        Func<string?, JobProgress, CancellationToken, T> work, string? password = null) where T : class
    {
        while (true)
        {
            using var busy = Core.Work.Begin("Archives is working on files");
            var job = new Job(title);
            show(job);
            job._timer.Start();
            job._clock.Start();
            bool wasWrong;
            try
            {
                var used = password;
                return await Task.Run(() => work(used, job._progress, job._cancel.Token));
            }
            catch (OperationCanceledException) { return null; }
            catch (ArchivePasswordException error) { wasWrong = error.WasWrong; }
            finally
            {
                job._timer.Stop();
                show(null);
            }
            password = await askPassword(wasWrong);
            if (password is null) return null;
        }
    }

    /// <summary>What to tell the person. Our own messages are already readable.</summary>
    public static string Explain(Exception error) => error switch
    {
        ArchiveException => error.Message,
        UnauthorizedAccessException => "Windows doesn't allow that here. Choose another folder, such as Documents or Downloads.",
        DllNotFoundException => "7z.dll is missing from the Essentials folder. Extract the Essentials download again.",
        IOException when (error.HResult & 0xFFFF) is 0x70 or 0x27 => "The drive is full. Nothing was left behind.",
        IOException when (error.HResult & 0xFFFF) is 0x20 => "Another program is using that file. Close it and try again.",
        _ => error.Message,
    };
}
