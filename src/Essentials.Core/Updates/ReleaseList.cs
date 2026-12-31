using System.Text.Json;
using System.Text.RegularExpressions;

namespace Essentials.Core.Updates;

/// <summary>The setup file of a release, with what GitHub measured when it was uploaded.</summary>
public sealed record SetupFile(string Name, Uri Address, long Size, string Sha256);

/// <summary>A newer version. Without a setup file it can only be fetched by hand, from its page.</summary>
public sealed record Release(AppVersion Version, Uri Page, SetupFile? Setup);

/// <summary>
/// Reads GitHub's list of releases. Releases are published by hand, so the version comes from the name of
/// the attached file. Tags and the pre-release tick can be wrong: beta 2 was tagged "App" and not ticked.
/// </summary>
public static partial class ReleaseList
{
    /// <summary>The newest release after <paramref name="current"/>, or null. A finished version is never offered a beta.</summary>
    public static Release? FindNewer(string json, AppVersion current)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("GitHub did not send a list of releases.");
        Release? newest = null;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (Read(item) is not { } release || release.Version.CompareTo(current) <= 0) continue;
            if (release.Version.IsTest && !current.IsTest) continue;
            var order = release.Version.CompareTo(newest?.Version);
            if (order > 0 || order == 0 && newest!.Setup is null) newest = release;
        }
        return newest;
    }

    private static Release? Read(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || Flag(item, "draft") || GitHubAddress(Text(item, "html_url")) is not { } page) return null;
        if (!item.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

        AppVersion? version = null;
        SetupFile? setup = null;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = Text(asset, "name") ?? "";
            var match = FileName().Match(name);
            if (!match.Success || Text(asset, "state") != "uploaded" || !AppVersion.TryParse(match.Groups[1].Value, out var found)) continue;
            // If the names disagree, the newer one is the release.
            var order = found.CompareTo(version);
            if (order < 0) continue;
            if (order > 0) setup = null;
            version = found;
            if (match.Groups[2].Value == "setup.exe") setup = ReadSetup(asset, name);
        }
        return version is null ? null : new Release(version, page, setup);
    }

    private static SetupFile? ReadSetup(JsonElement asset, string name)
    {
        var digest = Digest().Match(Text(asset, "digest") ?? "");
        if (!digest.Success || GitHubAddress(Text(asset, "browser_download_url")) is not { } address) return null;
        if (!asset.TryGetProperty("size", out var size) || !size.TryGetInt64(out var bytes) || bytes <= 0) return null;
        return new SetupFile(name, address, bytes, digest.Groups[1].Value);
    }

    /// <summary>These addresses are opened or downloaded, so nothing but GitHub over HTTPS gets through.</summary>
    private static Uri? GitHubAddress(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var address) && address is { Scheme: "https", Host: "github.com", IsDefaultPort: true } ? address : null;

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Flag(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    [GeneratedRegex(@"^Essentials-([0-9A-Za-z.-]+?)-(setup\.exe|win-x64\.zip)\z")]
    private static partial Regex FileName();

    [GeneratedRegex(@"^sha256:([0-9a-fA-F]{64})\z")]
    private static partial Regex Digest();
}
