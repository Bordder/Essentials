using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using Essentials.FileIndex;

namespace Essentials.Tools.FileSearch;

/// <summary>
/// Runs the helper that reads the file table of NTFS drives as administrator, and hands the results to the index.
/// The helper runs once per request and exits. Nothing with those rights stays behind.
/// </summary>
internal static class FastScan
{
    private const string Helper = "Essentials.FileIndex.Helper.exe";
    private const int CancelledByPerson = 1223;

    /// <summary>Returns null when all went well, or what to tell the person.</summary>
    public static Task<string?> RunAsync(FileSearchTool tool, nint window) => Task.Run(async () =>
    {
        var ntfs = Drive.All().Where(d => d is { IsNtfs: true, IsNetwork: false }).Select(d => d.Root).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sessions = tool.Index.Sessions.Where(s => ntfs.Contains(s.Root) && char.IsAsciiLetter(s.Root[0])).ToDictionary(s => char.ToUpperInvariant(s.Root[0]));
        if (sessions.Count == 0) return "None of the chosen drives use NTFS, so they are scanned the normal way.";

        foreach (var session in sessions.Values) session.BeginReplace();
        try { return await RunHelperAsync(tool, sessions, window); }
        catch (Win32Exception error) when (error.NativeErrorCode == CancelledByPerson)
        {
            return "Administrator rights were not given, so the normal scan runs instead.";
        }
        catch (Exception error) when (error is IOException or Win32Exception or OperationCanceledException or UnauthorizedAccessException or OutOfMemoryException)
        {
            tool.Log("The fast scan failed", error);
            return "The fast scan did not work, so the normal scan runs instead. The log has the details.";
        }
        finally
        {
            foreach (var session in sessions.Values) ScanNormally(session); // only those that got no answer are left
        }
    });

    private static void ScanNormally(DriveSession session)
    {
        session.EndReplace(null);
        session.Rescan();
    }

    private static async Task<string?> RunHelperAsync(FileSearchTool tool, Dictionary<char, DriveSession> sessions, nint window)
    {
        var name = $"Essentials.FileIndex.{Guid.NewGuid():N}";
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 1 << 20, 0);
        var letters = string.Concat(sessions.Keys.Order());
        using var helper = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, Helper), $"{name} {letters}")
        {
            UseShellExecute = true, // needed for the administrator question
            ErrorDialog = false,
            ErrorDialogParentHandle = window,
        }) ?? throw new IOException("The helper did not start.");

        using var gone = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        _ = helper.WaitForExitAsync(CancellationToken.None).ContinueWith(_ => { try { gone.Cancel(); } catch (ObjectDisposedException) { } }, TaskScheduler.Default);
        await pipe.WaitForConnectionAsync(gone.Token);

        await using var input = new BufferedStream(pipe, 1 << 20);
        var problems = new List<string>();
        for (var left = sessions.Count; left > 0; left--)
        {
            var (letter, index, problem) = FastScanMessage.Read(input);
            if (!sessions.Remove(letter, out var session)) throw new IOException("The helper answered for a drive nobody asked about.");
            if (index is not null && !index.Root.Equals(session.Root, StringComparison.OrdinalIgnoreCase)) index = null;
            if (index is null)
            {
                tool.Log($"The fast scan of {letter}: failed. {problem}", null);
                problems.Add($"{letter}:");
            }
            if (index is null) ScanNormally(session);
            else session.EndReplace(index);
        }
        return problems.Count == 0 ? null : $"The fast scan did not work on {string.Join(" and ", problems)}, so the normal scan runs there instead.";
    }
}
