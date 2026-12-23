using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using LeLo.Core.Models;
using LeLo.Core.Utilities;

namespace LeLo.Core.Services;

public sealed class GitHubReleaseClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public GitHubReleaseClient(HttpClient? httpClient = null)
    {
        if (httpClient is null)
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(20)
            };
            _ownsHttpClient = true;
        }
        else
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }

        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppConstants.UserAgent);
        }

        if (!_httpClient.DefaultRequestHeaders.Accept.Any())
        {
            _httpClient.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        }

        if (!_httpClient.DefaultRequestHeaders.Contains("X-GitHub-Api-Version"))
        {
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        }
    }

    public async Task<FetchResult> FetchLatestReleaseAsync(RepoIdentifier repo, CancellationToken cancellationToken = default)
    {
        try
        {
            using var latestResponse = await _httpClient.GetAsync(repo.LatestReleaseApiUrl, cancellationToken).ConfigureAwait(false);
            var (remaining, resetAt) = ParseRateLimitHeaders(latestResponse.Headers);

            if (IsRateLimited(latestResponse.StatusCode, remaining))
            {
                return BuildRateLimitFailure(repo, remaining, resetAt);
            }

            if (latestResponse.IsSuccessStatusCode)
            {
                var body = await latestResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var dto = JsonSerializer.Deserialize<GitHubReleaseDto>(body, JsonOptions);
                if (dto is null)
                {
                    return FetchResult.Failure(
                        FetchErrorKind.ApiError,
                        "Unexpected GitHub response",
                        "GitHub returned an empty or unreadable release payload.",
                        repo);
                }

                return FetchResult.Success(MapRelease(repo, dto));
            }

            if (latestResponse.StatusCode == HttpStatusCode.NotFound)
            {
                // /releases/latest returns 404 for BOTH:
                // 1) repo doesn't exist / is private
                // 2) repo exists but has NO stable release (no releases yet OR only pre-releases/drafts)
                return await DiagnoseNotFoundAsync(repo, cancellationToken).ConfigureAwait(false);
            }

            if (latestResponse.StatusCode == HttpStatusCode.Forbidden)
            {
                return FetchResult.Failure(
                    FetchErrorKind.ApiError,
                    "Access denied by GitHub",
                    $"GitHub refused the request for '{repo.FullName}' (HTTP 403). If this repository is private, LeLo only supports public repositories.",
                    repo,
                    "Verify the repository is public and try again.");
            }

            return FetchResult.Failure(
                FetchErrorKind.ApiError,
                $"GitHub API error (HTTP {(int)latestResponse.StatusCode})",
                $"Could not fetch the latest release for '{repo.FullName}'. GitHub returned {latestResponse.ReasonPhrase ?? latestResponse.StatusCode.ToString()}.",
                repo,
                "Please try again in a moment.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return FetchResult.Failure(
                FetchErrorKind.NetworkError,
                "Request timed out",
                $"GitHub took too long to respond while checking '{repo.FullName}'.",
                repo,
                "Check your internet connection and try again.");
        }
        catch (HttpRequestException ex)
        {
            return FetchResult.Failure(
                FetchErrorKind.NetworkError,
                "Network connection failed",
                $"Could not reach GitHub API ({ex.Message}).",
                repo,
                "Check your internet connection, proxy, or firewall settings and try again.");
        }
        catch (JsonException)
        {
            return FetchResult.Failure(
                FetchErrorKind.ApiError,
                "Invalid data from GitHub",
                "LeLo received malformed JSON from the GitHub API.",
                repo);
        }
    }

    private async Task<FetchResult> DiagnoseNotFoundAsync(RepoIdentifier repo, CancellationToken cancellationToken)
    {
        try
        {
            using var releasesResponse = await _httpClient.GetAsync(repo.ReleasesApiUrl, cancellationToken).ConfigureAwait(false);
            var (remaining, resetAt) = ParseRateLimitHeaders(releasesResponse.Headers);

            if (IsRateLimited(releasesResponse.StatusCode, remaining))
            {
                return BuildRateLimitFailure(repo, remaining, resetAt);
            }

            if (releasesResponse.StatusCode == HttpStatusCode.NotFound)
            {
                return FetchResult.Failure(
                    FetchErrorKind.RepoNotFoundOrPrivate,
                    "Repository not found or private",
                    $"'{repo.FullName}' could not be accessed. It either does not exist, was renamed, or is a private repository.",
                    repo,
                    "Double-check the spelling and make sure the repository is public.");
            }

            if (releasesResponse.IsSuccessStatusCode)
            {
                var body = await releasesResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var list = JsonSerializer.Deserialize<List<GitHubReleaseDto>>(body, JsonOptions) ?? [];

                var prereleases = list.Where(r => r.Prerelease && !r.Draft).ToList();
                if (prereleases.Count > 0)
                {
                    var latestPre = prereleases[0];
                    return FetchResult.Failure(
                        FetchErrorKind.OnlyPrereleases,
                        "Only pre-releases found",
                        $"'{repo.FullName}' has no stable release yet. The latest pre-release is '{latestPre.TagName}'.",
                        repo,
                        "Open the Releases page in your browser if you want to download a pre-release build.");
                }

                return FetchResult.Failure(
                    FetchErrorKind.NoReleases,
                    "No published releases yet",
                    $"'{repo.FullName}' exists and is public, but it does not have any published GitHub Releases yet.",
                    repo,
                    "Check back after the project publishes its first release (e.g., v0.1).");
            }

            return FetchResult.Failure(
                FetchErrorKind.NoReleases,
                "No release found",
                $"No latest stable release was found for '{repo.FullName}'.",
                repo);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return FetchResult.Failure(
                FetchErrorKind.NetworkError,
                "Request timed out",
                $"GitHub timed out while checking releases for '{repo.FullName}'.",
                repo);
        }
        catch (HttpRequestException)
        {
            return FetchResult.Failure(
                FetchErrorKind.RepoNotFoundOrPrivate,
                "Repository unavailable",
                $"Could not verify whether '{repo.FullName}' exists or has releases.",
                repo);
        }
    }

    private static FetchResult BuildRateLimitFailure(RepoIdentifier repo, int? remaining, DateTimeOffset? resetAt)
    {
        var resetText = resetAt is not null
            ? $" It resets in about {ByteFormatter.FormatDurationUntil(resetAt.Value)} (at {resetAt.Value.ToLocalTime():t})."
            : " Please wait a while before trying again.";

        return FetchResult.Failure(
            FetchErrorKind.RateLimited,
            "GitHub API rate limit reached",
            $"Unauthenticated GitHub API requests are temporarily rate-limited.{resetText}",
            repo,
            "Wait until the limit resets — your fetcher will resume automatically.",
            resetAt,
            remaining);
    }

    private static bool IsRateLimited(HttpStatusCode statusCode, int? remaining) =>
        statusCode == (HttpStatusCode)429 ||
        (statusCode == HttpStatusCode.Forbidden && remaining == 0);

    private static (int? Remaining, DateTimeOffset? ResetAt) ParseRateLimitHeaders(HttpResponseHeaders headers)
    {
        int? remaining = null;
        if (headers.TryGetValues("X-RateLimit-Remaining", out var remValues) &&
            int.TryParse(remValues.FirstOrDefault(), out var parsedRem))
        {
            remaining = parsedRem;
        }

        DateTimeOffset? resetAt = null;
        if (headers.TryGetValues("X-RateLimit-Reset", out var resetValues) &&
            long.TryParse(resetValues.FirstOrDefault(), out var unixSeconds))
        {
            resetAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }

        return (remaining, resetAt);
    }

    private static ReleaseInfo MapRelease(RepoIdentifier repo, GitHubReleaseDto dto)
    {
        var assets = (dto.Assets ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.Name) && !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl))
            .Select(a => new ReleaseAsset(
                a.Id,
                a.Name,
                a.BrowserDownloadUrl,
                a.Size,
                a.DownloadCount,
                a.ContentType ?? string.Empty))
            .ToList();

        return new ReleaseInfo(
            repo,
            dto.TagName ?? string.Empty,
            dto.Name ?? string.Empty,
            dto.PublishedAt,
            string.IsNullOrWhiteSpace(dto.HtmlUrl) ? repo.ReleasesUrl : dto.HtmlUrl,
            dto.Prerelease,
            dto.Draft,
            assets);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("browser_download_url")]
        public string BrowserDownloadUrl { get; set; } = string.Empty;

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("download_count")]
        public int DownloadCount { get; set; }

        [JsonPropertyName("content_type")]
        public string? ContentType { get; set; }
    }
}
