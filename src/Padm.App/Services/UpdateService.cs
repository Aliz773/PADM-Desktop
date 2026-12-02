using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Padm.App.Services;

public sealed record UpdateCheckResult(
    bool HasUpdate,
    bool LatestHasWindowsAsset,
    bool LatestIsNewer,
    string LatestTag,
    string? ReleaseUrl,
    string? AssetName,
    string? AssetUrl,
    string? Notes);

public sealed class UpdateService
{
    private const string ReleasesApi = "https://api.github.com/repos/Aliz773/PADM-Desktop/releases?per_page=20";
    private const string TagsApi = "https://api.github.com/repos/Aliz773/PADM-Desktop/tags?per_page=100";
    private const string ReleaseTagApi = "https://api.github.com/repos/Aliz773/PADM-Desktop/releases/tags/";
    private static readonly HttpClient Http = CreateClient();

    public async Task<UpdateCheckResult?> CheckAsync(Version current, CancellationToken cancellationToken)
    {
        var releases = await FetchReleasesAsync(cancellationToken).ConfigureAwait(false);

        // GitHub occasionally lags behind on the releases list for a new
        // repository. The tags endpoint and the per-tag release endpoint are
        // served from a different index, so they are a useful fallback.
        if (releases.Count == 0)
        {
            releases = await FetchReleasesFromTagsAsync(cancellationToken).ConfigureAwait(false);
        }

        if (releases.Count == 0)
        {
            return null;
        }

        ReleaseInfo? latest = null;
        ReleaseInfo? latestWindows = null;

        foreach (var info in releases)
        {
            if (latest is null || info.Version > latest.Version)
            {
                latest = info;
            }

            if (info.AssetUrl is not null && (latestWindows is null || info.Version > latestWindows.Version))
            {
                latestWindows = info;
            }
        }

        if (latest is null)
        {
            return null;
        }

        var effective = latestWindows ?? latest;
        var hasUpdate = latestWindows is not null && latestWindows.Version > current;

        return new UpdateCheckResult(
            hasUpdate,
            latestWindows is not null && latestWindows.Version >= latest.Version,
            latest.Version > current,
            latest.Tag,
            effective.ReleaseUrl,
            effective.AssetName,
            effective.AssetUrl,
            effective.Notes);
    }

    private static async Task<List<ReleaseInfo>> FetchReleasesAsync(CancellationToken cancellationToken)
    {
        var releases = new List<ReleaseInfo>();
        using var document = await GetJsonAsync(ReleasesApi, cancellationToken).ConfigureAwait(false);
        if (document is null)
        {
            return releases;
        }

        switch (document.RootElement.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var release in document.RootElement.EnumerateArray())
                {
                    var info = ParseRelease(release);
                    if (info is not null)
                    {
                        releases.Add(info);
                    }
                }

                break;

            case JsonValueKind.Object:
                var single = ParseRelease(document.RootElement);
                if (single is not null)
                {
                    releases.Add(single);
                }

                break;
        }

        return releases;
    }

    private static async Task<List<ReleaseInfo>> FetchReleasesFromTagsAsync(CancellationToken cancellationToken)
    {
        var releases = new List<ReleaseInfo>();
        using var document = await GetJsonAsync(TagsApi, cancellationToken).ConfigureAwait(false);
        if (document is null || document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return releases;
        }

        var tags = new List<(Version Version, string Name)>();
        foreach (var tagElement in document.RootElement.EnumerateArray())
        {
            var name = tagElement.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString() ?? ""
                : "";
            var version = ParseVersion(name);
            if (version is not null)
            {
                tags.Add((version, name));
            }
        }

        foreach (var (_, tag) in tags.OrderByDescending(tag => tag.Version).Take(5))
        {
            var url = ReleaseTagApi + Uri.EscapeDataString(tag);
            using var releaseDocument = await GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            if (releaseDocument is null || releaseDocument.RootElement.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var info = ParseRelease(releaseDocument.RootElement);
            if (info is not null)
            {
                releases.Add(info);
            }
        }

        return releases;
    }

    private static async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static ReleaseInfo? ParseRelease(JsonElement release)
    {
        if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
        {
            return null;
        }

        var tag = release.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? "" : "";
        var version = ParseVersion(tag);
        if (version is null)
        {
            return null;
        }

        var url = release.TryGetProperty("html_url", out var urlElement) ? urlElement.GetString() : null;
        var notes = release.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() : null;

        string? assetName = null;
        string? assetUrl = null;
        if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            var bestScore = -1;
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? "" : "";
                if (!IsWindowsAsset(name))
                {
                    continue;
                }

                var score = ArchitectureScore(name);
                if (score <= bestScore)
                {
                    continue;
                }

                bestScore = score;
                assetName = name;
                assetUrl = asset.TryGetProperty("browser_download_url", out var downloadElement)
                    ? downloadElement.GetString()
                    : null;

                if (score >= 3)
                {
                    break;
                }
            }

            // Do not offer a build for a different CPU architecture.
            if (bestScore <= 0)
            {
                assetName = null;
                assetUrl = null;
            }
        }

        return new ReleaseInfo(version, tag, url, assetName, assetUrl, notes);
    }

    private static bool IsWindowsAsset(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var lower = name.ToLowerInvariant();

        // Checksum lists also contain "windows" in their names.
        if (lower.EndsWith(".sha256", StringComparison.Ordinal) ||
            lower.EndsWith(".sha256.txt", StringComparison.Ordinal) ||
            lower.EndsWith(".sha512", StringComparison.Ordinal) ||
            lower.EndsWith(".asc", StringComparison.Ordinal) ||
            lower.EndsWith(".txt", StringComparison.Ordinal))
        {
            return false;
        }

        return lower.Contains("windows", StringComparison.Ordinal) ||
               lower.EndsWith(".exe", StringComparison.Ordinal) ||
               lower.EndsWith(".msi", StringComparison.Ordinal) ||
               lower.EndsWith(".msix", StringComparison.Ordinal);
    }

    /// <summary>
    /// Scores how well an asset matches the architecture of the running app:
    /// 3 = exact match, 2 = no architecture marker, 0 = a different CPU.
    /// </summary>
    private static int ArchitectureScore(string name)
    {
        var lower = name.ToLowerInvariant();
        var x64 = HasArchMarker(lower, "x64") ||
                  HasArchMarker(lower, "amd64") ||
                  HasArchMarker(lower, "x86_64");
        var x86 = HasArchMarker(lower, "x86") ||
                  HasArchMarker(lower, "i386") ||
                  HasArchMarker(lower, "i686");
        var arm64 = HasArchMarker(lower, "arm64") ||
                    HasArchMarker(lower, "aarch64");

        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 when x64 => 3,
            Architecture.X64 when x86 || arm64 => 0,
            Architecture.X64 => 2,
            Architecture.X86 when x86 => 3,
            Architecture.X86 when x64 || arm64 => 0,
            Architecture.X86 => 2,
            Architecture.Arm64 when arm64 => 3,
            Architecture.Arm64 when x64 || x86 => 0,
            Architecture.Arm64 => 2,
            _ => x64 || x86 || arm64 ? 0 : 1
        };
    }

    private static bool HasArchMarker(string lower, string marker)
    {
        return lower.Contains($"-{marker}.", StringComparison.Ordinal) ||
               lower.Contains($"-{marker}-", StringComparison.Ordinal) ||
               lower.Contains($"_{marker}.", StringComparison.Ordinal) ||
               lower.Contains($"_{marker}-", StringComparison.Ordinal);
    }

    private static Version? ParseVersion(string tag)
    {
        var value = tag.Trim().TrimStart('v', 'V');
        var dash = value.IndexOf('-');
        if (dash >= 0)
        {
            value = value[..dash];
        }

        return Version.TryParse(value, out var version) ? version : null;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "PADM-Windows/1.1");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        return client;
    }

    private sealed record ReleaseInfo(
        Version Version,
        string Tag,
        string? ReleaseUrl,
        string? AssetName,
        string? AssetUrl,
        string? Notes);
}
