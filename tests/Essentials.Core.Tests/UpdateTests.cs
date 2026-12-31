using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Essentials.Core.Updates;

namespace Essentials.Core.Tests;

public class AppVersionTests
{
    private static AppVersion V(string text) => AppVersion.TryParse(text, out var version) ? version : throw new FormatException(text);

    [Theory]
    [InlineData("1.0.0-beta3", "1.0.0-beta4")]
    [InlineData("1.0.0-beta9", "1.0.0-beta10")]
    [InlineData("1.0.0-beta.9", "1.0.0-beta.10")]
    [InlineData("1.0.0-beta10", "1.0.0-rc1")]
    [InlineData("1.0.0-beta4", "1.0.0")]
    [InlineData("1.0.0", "1.0.1-beta1")]
    [InlineData("1.9.0", "1.10.0")]
    public void Orders_versions(string older, string newer)
    {
        Assert.True(V(older).CompareTo(V(newer)) < 0);
        Assert.True(V(newer).CompareTo(V(older)) > 0);
    }

    [Fact]
    public void Ignores_build_information_and_reads_well()
    {
        Assert.Equal(0, V("1.0.0-beta3+c5d83aa").CompareTo(V("1.0.0-beta3")));
        Assert.Equal("1.0.0 beta 3", V("1.0.0-beta3+c5d83aa").ToString());
        Assert.Equal("1.2.0", V("1.2.0").ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("App")]
    [InlineData("1.0")]
    [InlineData("1.0.0-../x")]
    [InlineData("99999999999.0.0")]
    public void Rejects_what_is_not_a_version(string? text) => Assert.False(AppVersion.TryParse(text, out _));
}

public class ReleaseListTests
{
    private const string Hash = "1667c7405b6d63729b665382cff2448b218f8977331d8d6bd7aed9b37b7b90ed";
    private static readonly AppVersion Beta3 = AppVersion.TryParse("1.0.0-beta3", out var v) ? v : null!;

    internal static object Asset(string name, long size = 10, string? digest = "sha256:" + Hash, string? url = null, string state = "uploaded") =>
        new { name, size, digest, state, browser_download_url = url ?? $"https://github.com/alfbaggers/Essentials/releases/download/x/{name}" };

    internal static object Item(string tag, bool draft, params object[] assets) =>
        new { tag_name = tag, draft, prerelease = false, html_url = $"https://github.com/alfbaggers/Essentials/releases/tag/{tag}", assets };

    private static Release? Find(AppVersion current, params object[] releases) => ReleaseList.FindNewer(JsonSerializer.Serialize(releases), current);

    [Fact]
    public void Reads_the_version_from_the_file_name_because_the_tag_can_be_anything()
    {
        var found = Find(Beta3,
            Item("App", false, Asset("7zip-26.07-source.tar.gz"), Asset("Essentials-1.0.0-beta2-win-x64.zip")),
            Item("whatever", false, Asset("Essentials-1.0.0-beta4-win-x64.zip"), Asset("Essentials-1.0.0-beta4-setup.exe", 123)));
        Assert.Equal("1.0.0-beta4", found!.Version.Text);
        Assert.Equal(123, found.Setup!.Size);
        Assert.Equal(Hash, found.Setup.Sha256);
    }

    [Fact]
    public void Picks_the_newest_and_skips_drafts_and_old_ones()
    {
        var found = Find(Beta3,
            Item("a", false, Asset("Essentials-1.0.0-beta4-setup.exe")),
            Item("b", false, Asset("Essentials-1.0.0-beta10-setup.exe")),
            Item("c", true, Asset("Essentials-1.0.0-setup.exe")));
        Assert.Equal("1.0.0-beta10", found!.Version.Text);
        Assert.Null(Find(Beta3, Item("a", false, Asset("Essentials-1.0.0-beta3-setup.exe"))));
        Assert.Null(Find(Beta3));
    }

    [Fact]
    public void A_finished_version_is_not_offered_a_beta()
    {
        Assert.True(AppVersion.TryParse("1.0.0", out var finished));
        Assert.Null(Find(finished, Item("a", false, Asset("Essentials-1.1.0-beta1-setup.exe"))));
        Assert.NotNull(Find(finished, Item("a", false, Asset("Essentials-1.1.0-setup.exe"))));
    }

    [Fact]
    public void Without_a_setup_it_can_trust_there_is_only_the_page()
    {
        const string name = "Essentials-1.0.0-beta4-setup.exe";
        foreach (var asset in new[]
        {
            Asset("Essentials-1.0.0-beta4-win-x64.zip"),
            Asset(name, digest: null),
            Asset(name, digest: "sha256:123"),
            Asset(name, size: 0),
            Asset(name, url: "https://example.com/setup.exe"),
            Asset(name, url: "http://github.com/setup.exe"),
        })
            Assert.Null(Find(Beta3, Item("a", false, asset))!.Setup);
        Assert.Null(Find(Beta3, Item("a", false, Asset(name, state: "starter"))));
    }

    [Fact]
    public void Anything_but_a_list_is_an_error() => Assert.ThrowsAny<JsonException>(() => ReleaseList.FindNewer("{\"message\":\"no\"}", Beta3));
}

public sealed class DownloadTests : IDisposable
{
    private static readonly byte[] Content = RandomNumberGenerator.GetBytes(300_000);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private readonly AppVersion _version = AppVersion.TryParse("1.0.0-beta3", out var v) ? v : null!;

    private sealed class Handler(Func<CancellationToken, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(answer(cancel));
    }

    private sealed class StuckStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return 0;
        }
    }

    private GitHubUpdates Source(HttpContent content, HttpStatusCode code = HttpStatusCode.OK) =>
        new(_version, _folder, new Handler(_ => new HttpResponseMessage(code) { Content = content })) { StallLimit = TimeSpan.FromMilliseconds(200) };

    private static SetupFile Setup(long? size = null) => new("Essentials-1.0.0-beta4-setup.exe", new Uri("https://github.com/x"),
        size ?? Content.Length, Convert.ToHexStringLower(SHA256.HashData(Content)));

    private static readonly IProgress<double> NoProgress = new Progress<double>();

    [Fact]
    public async Task Keeps_a_file_that_matches()
    {
        using var source = Source(new ByteArrayContent(Content));
        var path = await source.Download(Setup(), NoProgress, default);
        Assert.Equal(Content, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(_folder));
        source.Clear();
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task Deletes_a_file_that_is_changed_too_short_or_too_long()
    {
        var changed = (byte[])Content.Clone();
        changed[1000] ^= 1;
        foreach (var bytes in new[] { changed, Content[..^1], [.. Content, 0] })
        {
            using var source = Source(new ByteArrayContent(bytes));
            await Assert.ThrowsAsync<UpdateException>(() => source.Download(Setup(), NoProgress, default));
            Assert.Empty(Directory.GetFiles(_folder));
        }
    }

    [Fact]
    public async Task Gives_up_on_a_stuck_download_but_tells_it_apart_from_cancelling()
    {
        using var source = Source(new StreamContent(new StuckStream()));
        await Assert.ThrowsAsync<UpdateException>(() => source.Download(Setup(), NoProgress, default));
        using var again = Source(new StreamContent(new StuckStream()));
        using var cancel = new CancellationTokenSource(20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => again.Download(Setup(), NoProgress, cancel.Token));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.OK)] // a sign-in page from a hotel network
    public async Task Explains_a_failed_check(HttpStatusCode code)
    {
        using var source = Source(new StringContent("<html>"), code);
        await Assert.ThrowsAsync<UpdateException>(() => source.FindNewer(default));
    }

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }
}

[Collection("Work")]
public class UpdateModelTests : IUpdateSource, ISetupRunner
{
    private static readonly SetupFile File = new("s.exe", new Uri("https://github.com/s"), 100_000_000, "");
    private readonly List<Uri> _pages = [];
    private readonly UpdateModel _model;
    private Func<Release?> _find;
    private Func<CancellationToken, Task<string>> _download = _ => Task.FromResult("file");
    private Func<Task<int>> _run = () => Task.FromResult(1);
    private int _downloads, _runs;

    public UpdateModelTests()
    {
        _find = () => Release(File);
        _model = new UpdateModel(Version("1.0.0-beta3"), this, this, _pages.Add, (_, _) => { });
    }

    private static AppVersion Version(string text) => AppVersion.TryParse(text, out var v) ? v : null!;
    private static Release Release(SetupFile? setup) => new(Version("1.0.0-beta4"), new Uri("https://github.com/page"), setup);

    public bool IsInstalled { get; set; } = true;
    Task<Release?> IUpdateSource.FindNewer(CancellationToken cancel) => Task.FromResult(_find());
    Task<string> IUpdateSource.Download(SetupFile setup, IProgress<double> progress, CancellationToken cancel) { _downloads++; return _download(cancel); }
    Task<int> ISetupRunner.Run(string path, SetupFile setup) { _runs++; return _run(); }

    [Fact]
    public async Task One_press_downloads_and_installs()
    {
        await _model.Check();
        Assert.True(_model.HasUpdate);
        Assert.Equal("Update to 1.0.0 beta 4", _model.ButtonText);
        var setup = new TaskCompletionSource<int>();
        _run = () => setup.Task;
        var press = _model.Press();
        Assert.Equal((UpdateStep.Installing, 1, 1), (_model.Step, _downloads, _runs));
        await _model.Press();
        await _model.Check(quiet: true);
        Assert.Equal(1, _runs);
        setup.SetResult(2);
        await press;
        Assert.Equal(UpdateStep.Available, _model.Step);
        Assert.True(_model.HasProblem);
    }

    [Fact]
    public async Task Up_to_date_then_a_quiet_failure_says_nothing()
    {
        _find = () => null;
        await _model.Press();
        Assert.Equal((UpdateStep.UpToDate, false), (_model.Step, _model.HasUpdate));
        _find = () => throw new UpdateException("offline");
        await _model.Check(quiet: true);
        Assert.Equal((UpdateStep.UpToDate, false), (_model.Step, _model.HasProblem));
        await _model.Press();
        Assert.Equal("offline", _model.Problem);
    }

    [Fact]
    public async Task Waits_for_work_that_was_started_during_the_download_and_does_not_download_twice()
    {
        await _model.Check();
        IDisposable? work = null;
        _download = _ => { work = Work.Begin("Clips is recording"); return Task.FromResult("file"); };
        await _model.Press();
        Assert.Equal((UpdateStep.Available, 0), (_model.Step, _runs));
        Assert.StartsWith("Clips is recording", _model.Problem);
        work!.Dispose();
        await _model.Press();
        Assert.Equal((1, 1), (_downloads, _runs));
    }

    [Fact]
    public async Task Pressing_during_the_download_cancels_it()
    {
        await _model.Check();
        _download = async cancel => { await Task.Delay(Timeout.Infinite, cancel); return ""; };
        var press = _model.Press();
        Assert.Equal("Cancel", _model.ButtonText);
        await _model.Press();
        await press;
        Assert.Equal((UpdateStep.Available, false, 0), (_model.Step, _model.HasProblem, _runs));
    }

    [Fact]
    public async Task Without_a_setup_file_the_button_opens_the_page()
    {
        _find = () => Release(null);
        await _model.Check();
        await _model.Press();
        Assert.Single(_pages);
        Assert.Equal(0, _downloads);
    }

    [Fact]
    public async Task A_blocked_setup_is_explained_and_can_be_tried_again()
    {
        await _model.Check();
        _run = () => throw new UpdateException("Windows blocked the update.");
        await _model.Press();
        Assert.Equal(("Windows blocked the update.", true), (_model.Problem, _model.CanPress));
        await _model.Press();
        Assert.Equal(2, _downloads);
    }
}
