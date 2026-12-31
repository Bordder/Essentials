using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Essentials.Core.Updates;

/// <summary>An update problem whose message is written for the person using the app.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

public interface IUpdateSource
{
    Task<Release?> FindNewer(CancellationToken cancel);

    /// <summary>Downloads and checks the setup file. Returns where it is.</summary>
    Task<string> Download(SetupFile setup, IProgress<double> progress, CancellationToken cancel);
}

/// <summary>Looks for releases on GitHub and downloads them into a folder of the app's own.</summary>
public sealed class GitHubUpdates : IUpdateSource, IDisposable
{
    public const string Repository = "alfbaggers/Essentials";

    private readonly HttpClient _http;
    private readonly AppVersion _current;
    private readonly string _folder;

    public GitHubUpdates(AppVersion current, string folder, HttpMessageHandler? handler = null)
    {
        (_current, _folder) = (current, folder);
        _http = new HttpClient(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Essentials", current.Text));
    }

    /// <summary>How long a download may stand still before it counts as broken.</summary>
    public TimeSpan StallLimit { get; init; } = TimeSpan.FromSeconds(30);

    public async Task<Release?> FindNewer(CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases?per_page=30");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        try
        {
            using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UpdateException("GitHub is getting too many requests from your network. Try again in an hour.");
            if (!response.IsSuccessStatusCode)
                throw new UpdateException($"GitHub couldn't list the versions (error {(int)response.StatusCode}). Try again later.");
            return ReleaseList.FindNewer(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false), _current);
        }
        catch (System.Text.Json.JsonException error) { throw new UpdateException("GitHub sent something Essentials couldn't read. Try again later.", error); }
        catch (Exception error) when (IsConnection(error, cancel)) { throw new UpdateException("Couldn't reach GitHub. Check your internet connection.", error); }
    }

    public async Task<string> Download(SetupFile setup, IProgress<double> progress, CancellationToken cancel)
    {
        var path = Path.Combine(_folder, setup.Name);
        var partial = path + ".part";
        try
        {
            Clear();
            Directory.CreateDirectory(_folder);
            await Fetch(setup, partial, progress, cancel).ConfigureAwait(false);
            File.Move(partial, path, overwrite: true);
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException && !IsConnection(error, cancel))
        {
            throw new UpdateException($"Couldn't save the update: {error.Message}", error);
        }
        catch (Exception error) when (IsConnection(error, cancel))
        {
            throw new UpdateException("The download was cut off. Check your internet connection and try again.", error);
        }
        finally { TryDelete(partial); }
    }

    private async Task Fetch(SetupFile setup, string partial, IProgress<double> progress, CancellationToken cancel)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var response = await _http.GetAsync(setup.Address, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var from = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        await using var to = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var buffer = new byte[128 * 1024];
        long done = 0;
        var shown = -1;
        while (true)
        {
            stall.CancelAfter(StallLimit);
            int read;
            try { read = await from.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
            catch (IOException error) { throw new HttpRequestException("The connection was lost.", error); }
            if (read == 0) break;
            done += read;
            if (done > setup.Size) break;
            hash.AppendData(buffer, 0, read);
            await to.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
            var percent = (int)(100 * done / setup.Size);
            if (percent != shown) progress.Report((shown = percent) / 100.0);
        }
        if (done < setup.Size) throw new HttpRequestException("The file ended early.");
        if (done > setup.Size || !Matches(hash.GetHashAndReset(), setup))
            throw new UpdateException("The download isn't the file GitHub says it should be, so it was deleted. Try again.");
    }

    public static bool Matches(byte[] hash, SetupFile setup) => Convert.ToHexString(hash).Equals(setup.Sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>Removes downloads that are no longer needed. A setup that is still running keeps its file.</summary>
    public void Clear()
    {
        if (!Directory.Exists(_folder)) return;
        foreach (var file in Directory.GetFiles(_folder)) TryDelete(file);
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A timeout arrives as a cancellation that nobody asked for.</summary>
    private static bool IsConnection(Exception error, CancellationToken cancel) =>
        error is HttpRequestException || error is OperationCanceledException && !cancel.IsCancellationRequested;

    public void Dispose() => _http.Dispose();
}
