using System.Net.Http.Headers;
using System.Text.Json;

namespace MonitorFlow.Core.Services;

public sealed record UpdateCheckResult(
    bool Succeeded,
    bool UpdateAvailable,
    string CurrentVersion,
    string? LatestVersion,
    string ReleaseUrl,
    string? ErrorMessage = null);

/// <summary>
/// Comprueba de forma puntual (solo bajo demanda del usuario) si existe una versión más reciente
/// en GitHub Releases para FrameShift, sin telemetría ni tráfico automático en segundo plano.
/// </summary>
public static class UpdateCheckService
{
    public const string RepositoryUrl = "https://github.com/neckron2105-cyber/FrameShift";
    public const string ReleasesUrl = "https://github.com/neckron2105-cyber/FrameShift/releases";
    public const string IssuesUrl = "https://github.com/neckron2105-cyber/FrameShift/issues";
    public const string GuideEnUrl = "https://github.com/neckron2105-cyber/FrameShift/blob/main/docs/HOW_TO_USE.md";
    public const string GuideEsUrl = "https://github.com/neckron2105-cyber/FrameShift/blob/main/docs/HOW_TO_USE.es.md";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/neckron2105-cyber/FrameShift/releases/latest";

    private static readonly HttpClient SharedHttpClient = CreateDefaultHttpClient();

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("FrameShift", "1.0"));
        return client;
    }

    public static string NormalizeVersionString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";

        string trimmed = raw.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        int plusIdx = trimmed.IndexOf('+');
        if (plusIdx >= 0) trimmed = trimmed[..plusIdx];

        int dashIdx = trimmed.IndexOf('-');
        if (dashIdx >= 0) trimmed = trimmed[..dashIdx];

        if (Version.TryParse(trimmed, out var parsed))
        {
            int build = parsed.Build >= 0 ? parsed.Build : 0;
            return $"{parsed.Major}.{parsed.Minor}.{build}";
        }

        return trimmed;
    }

    public static bool TryParseSemVer(string? raw, out Version version)
    {
        string normalized = NormalizeVersionString(raw);
        if (Version.TryParse(normalized, out var parsed))
        {
            version = new Version(parsed.Major, parsed.Minor, parsed.Build >= 0 ? parsed.Build : 0);
            return true;
        }

        version = new Version(0, 0, 0);
        return false;
    }

    public static bool IsNewerVersion(string? currentVersion, string? latestTag)
    {
        if (!TryParseSemVer(currentVersion, out var current)) return false;
        if (!TryParseSemVer(latestTag, out var latest)) return false;
        return latest > current;
    }

    public static UpdateCheckResult ParseLatestReleaseJson(string json, string currentVersion)
    {
        string normalizedCurrent = NormalizeVersionString(currentVersion);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string? tagName = root.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == JsonValueKind.String
                ? tagEl.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(tagName))
            {
                return new UpdateCheckResult(false, false, normalizedCurrent, null, ReleasesUrl, Lang.T("Respuesta sin tag_name.", "Response without tag_name."));
            }

            string releaseUrl = ReleasesUrl;
            if (root.TryGetProperty("html_url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String)
            {
                string? candidate = urlEl.GetString();
                if (!string.IsNullOrWhiteSpace(candidate) &&
                    candidate.StartsWith(RepositoryUrl + "/", StringComparison.OrdinalIgnoreCase))
                {
                    releaseUrl = candidate;
                }
            }

            string normalizedLatest = NormalizeVersionString(tagName);
            bool newer = IsNewerVersion(normalizedCurrent, normalizedLatest);
            return new UpdateCheckResult(true, newer, normalizedCurrent, normalizedLatest, releaseUrl);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, normalizedCurrent, null, ReleasesUrl, ex.Message);
        }
    }

    public static async Task<UpdateCheckResult> CheckLatestReleaseAsync(
        string currentVersion,
        HttpClient? httpClient = null,
        CancellationToken ct = default)
    {
        string normalizedCurrent = NormalizeVersionString(currentVersion);
        try
        {
            var client = httpClient ?? SharedHttpClient;
            using var response = await client.GetAsync(LatestReleaseApiUrl, ct);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    false,
                    false,
                    normalizedCurrent,
                    null,
                    ReleasesUrl,
                    $"HTTP {(int)response.StatusCode}");
            }

            string json = await response.Content.ReadAsStringAsync(ct);
            return ParseLatestReleaseJson(json, normalizedCurrent);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, normalizedCurrent, null, ReleasesUrl, ex.Message);
        }
    }
}
