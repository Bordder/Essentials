using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace Essentials.Telemetry.Windows;

/// <summary>
/// Starts the helper as administrator, which makes Windows ask the person, and talks to it over a pipe that only
/// this Windows user can open. The helper leaves when this is disposed or the app ends.
/// </summary>
internal sealed class HelperLink : IAsyncDisposable
{
    private const int Declined = 1223;

    private readonly NamedPipeServerStream _pipe;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _writing = new(1, 1);

    private HelperLink(NamedPipeServerStream pipe)
    {
        _pipe = pipe;
        _writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true);
    }

    /// <exception cref="InvalidOperationException">With a message for the person.</exception>
    public static async Task<HelperLink> StartAsync()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Essentials.Helper.exe");
        if (!File.Exists(file)) throw new InvalidOperationException("Essentials.Helper.exe is missing. Unzip the whole app again.");

        var name = $"Essentials-{Guid.NewGuid():N}";
        var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            var start = new ProcessStartInfo(file, $"{name} {Environment.ProcessId}") { UseShellExecute = true, Verb = "runas" };
            using var helper = await Task.Run(() => Process.Start(start)) ?? throw new InvalidOperationException("Windows did not start the helper.");
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await pipe.WaitForConnectionAsync(limit.Token);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || client != helper.Id)
                throw new InvalidOperationException("Another program answered in place of the helper, so it was refused.");
            return new HelperLink(pipe);
        }
        catch (Exception error)
        {
            await pipe.DisposeAsync();
            throw error switch
            {
                Win32Exception { NativeErrorCode: Declined } => new InvalidOperationException("You chose No when Windows asked for permission."),
                OperationCanceledException => new InvalidOperationException("The helper started but did not answer. It must run under your own Windows account."),
                _ => error,
            };
        }
    }

    public async Task SendAsync(HelperCommand command)
    {
        await _writing.WaitAsync();
        try
        {
            await _writer.WriteLineAsync(Wire.Write(command));
            await _writer.FlushAsync();
        }
        finally { _writing.Release(); }
    }

    /// <summary>Runs until the helper leaves.</summary>
    public async Task ReadAsync(Action<HelperMessage> got)
    {
        using var reader = new StreamReader(_pipe, Encoding.UTF8, leaveOpen: true);
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            if (Wire.Read<HelperMessage>(line) is { } message) got(message);
    }

    public ValueTask DisposeAsync() => _pipe.DisposeAsync();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafeHandle pipe, out int processId);
}
