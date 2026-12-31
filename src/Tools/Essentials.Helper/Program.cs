using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Essentials.Telemetry;

namespace Essentials.Helper;

/// <summary>
/// Started by the app with a pipe name and the app's process id. It leaves as soon as the app closes the pipe.
/// The app can only switch two readings on or off, so another program that got hold of the pipe could do no more.
/// </summary>
internal static class Program
{
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SensorInterval = TimeSpan.FromSeconds(1);

    private static async Task<int> Main(string[] args)
    {
        if (args.Length != 2 || !int.TryParse(args[1], out var appId)) return 1;

        await using var pipe = new NamedPipeClientStream(".", args[0], PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(10_000);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverId) || serverId != appId) return 2;

        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true);
        using var writing = new SemaphoreSlim(1, 1);
        using var closed = new CancellationTokenSource();
        var wanted = new HelperCommand(false, false);

        var loops = new[] { FrameLoop(), SensorLoop() };
        try
        {
            while (await reader.ReadLineAsync() is { } line)
                if (Wire.Read<HelperCommand>(line) is { } command) Volatile.Write(ref wanted, command);
        }
        catch (IOException) { } // the app went away
        await closed.CancelAsync();
        await Task.WhenAll(loops);
        return 0;

        async Task FrameLoop()
        {
            FrameTrace? trace = null;
            try
            {
                while (await Wait(FrameInterval))
                {
                    var on = Volatile.Read(ref wanted).Frames;
                    if (!on)
                    {
                        trace?.Dispose();
                        trace = null;
                        continue;
                    }
                    try
                    {
                        trace ??= new FrameTrace();
                        await Send(new HelperMessage { Now = trace.NowMs, Frames = trace.Take() });
                    }
                    catch (Exception error) when (error is not IOException)
                    {
                        trace?.Dispose();
                        trace = null;
                        await Send(new HelperMessage { FrameProblem = error.Message });
                        await Wait(TimeSpan.FromSeconds(5));
                    }
                }
            }
            catch (IOException) { }
            finally { trace?.Dispose(); }
        }

        async Task SensorLoop()
        {
            DriverSensors? sensors = null;
            try
            {
                while (await Wait(SensorInterval))
                {
                    if (!Volatile.Read(ref wanted).Sensors)
                    {
                        sensors?.Dispose();
                        sensors = null;
                        continue;
                    }
                    try
                    {
                        sensors ??= new DriverSensors();
                        await Send(new HelperMessage { Sensors = sensors.Read(), Driver = DriverSensors.DriverInstalled, LogText = sensors.Problems });
                    }
                    catch (Exception error) when (error is not IOException)
                    {
                        sensors?.Dispose();
                        sensors = null;
                        await Send(new HelperMessage { SensorProblem = error.Message });
                        await Wait(TimeSpan.FromSeconds(5));
                    }
                }
            }
            catch (IOException) { }
            finally { sensors?.Dispose(); }
        }

        async Task<bool> Wait(TimeSpan time)
        {
            try { await Task.Delay(time, closed.Token); return true; }
            catch (OperationCanceledException) { return false; }
        }

        async Task Send(HelperMessage message)
        {
            await writing.WaitAsync();
            try
            {
                await writer.WriteLineAsync(Wire.Write(message));
                await writer.FlushAsync();
            }
            catch (ObjectDisposedException) { }
            finally { writing.Release(); }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out int processId);
}
