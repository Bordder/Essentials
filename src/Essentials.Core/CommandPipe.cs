using System.IO.Pipes;
using System.Text.Json;

namespace Essentials.Core;

/// <summary>Carries commands from a second launch to the running app. Only the same user can connect.</summary>
public static class CommandPipe
{
    private const int Listeners = 8;
    private static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(5);

    /// <summary>Listens until cancelled. Commands arrive on background threads.</summary>
    public static Task ListenAsync(string name, Action<ToolCommand> received, Action<string, Exception?> log, CancellationToken stop) =>
        Task.WhenAll(Enumerable.Range(0, Listeners).Select(_ => Task.Run(() => ListenOneAsync(name, received, log, stop), CancellationToken.None)));

    /// <summary>
    /// Sends one command. Waits for a free listener, which also covers the moment when the first
    /// launch owns the app but is still starting. Returns false when nothing accepted it in time.
    /// </summary>
    public static bool TrySend(string name, ToolCommand command, TimeSpan timeout, Action<NamedPipeClientStream>? connected = null)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            var remaining = deadline - Environment.TickCount64;
            if (remaining <= 0) return false;
            try
            {
                using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
                pipe.Connect(TimeSpan.FromMilliseconds(remaining));
                connected?.Invoke(pipe);
                using var writer = new BinaryWriter(pipe);
                writer.Write(JsonSerializer.Serialize(command));
                writer.Flush();
                if (pipe.ReadByte() == 1) return true; // the listener has the whole command
            }
            catch (Exception error) when (error is TimeoutException or UnauthorizedAccessException) { return false; }
            catch (IOException) { }

            // The listener went away while connecting. Sending twice is safe: the batcher drops repeats.
            Thread.Sleep(20);
        }
    }

    private static async Task ListenOneAsync(string name, Action<ToolCommand> received, Action<string, Exception?> log, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, Listeners,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);

                // Closing the pipe is what frees this listener from a sender that goes silent.
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(ReadLimit);
                await using var close = limit.Token.Register(pipe.Dispose);

                using var reader = new BinaryReader(pipe);
                var command = JsonSerializer.Deserialize<ToolCommand>(reader.ReadString());
                if (command is not { ToolId: not null, Action: not null, Files: not null }) continue;
                received(command);
                pipe.WriteByte(1);
                pipe.Flush();

                // Closing first could discard the answer before the sender reads it, so let the sender hang up.
                _ = pipe.ReadByte();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                if (stop.IsCancellationRequested) return;
                log("A command could not be received", error);
                try { await Task.Delay(200, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}
