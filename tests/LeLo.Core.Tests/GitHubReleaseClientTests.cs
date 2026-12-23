using System.Net;
using System.Text;
using LeLo.Core.Models;
using LeLo.Core.Services;
using Xunit;

namespace LeLo.Core.Tests;

public class GitHubReleaseClientTests
{
    private static readonly RepoIdentifier SampleRepo = new("tombytee-lab", "LeLo-Lab");

    [Fact]
    public async Task FetchLatestRelease_ValidResponse_MapsAssets()
    {
        const string json = """
        {
          "tag_name": "v0.1",
          "name": "LeLo v0.1",
          "html_url": "https://github.com/tombytee-lab/LeLo-Lab/releases/tag/v0.1",
          "published_at": "2026-12-22T12:00:00Z",
          "prerelease": false,
          "draft": false,
          "assets": [
            {
              "id": 42,
              "name": "LeLo-v0.1-win-x64-setup.exe",
              "browser_download_url": "https://github.com/tombytee-lab/LeLo-Lab/releases/download/v0.1/LeLo-v0.1-win-x64-setup.exe",
              "size": 123456,
              "download_count": 7,
              "content_type": "application/vnd.microsoft.portable-executable"
            }
          ]
        }
        """;

        using var handler = new StubHandler(_ => JsonResponse(HttpStatusCode.OK, json));
        using var http = new HttpClient(handler);
        using var client = new GitHubReleaseClient(http);

        var result = await client.FetchLatestReleaseAsync(SampleRepo);

        Assert.True(result.IsSuccess);
        Assert.Equal("v0.1", result.Release?.TagName);
        Assert.Single(result.Release!.Assets);
        Assert.Equal("LeLo-v0.1-win-x64-setup.exe", result.Release.Assets[0].Name);
    }

    [Fact]
    public async Task FetchLatestRelease_NoReleasesYet_ReturnsNoReleases()
    {
        using var handler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/releases/latest", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            return JsonResponse(HttpStatusCode.OK, "[]");
        });
        using var http = new HttpClient(handler);
        using var client = new GitHubReleaseClient(http);

        var result = await client.FetchLatestReleaseAsync(SampleRepo);

        Assert.False(result.IsSuccess);
        Assert.Equal(FetchErrorKind.NoReleases, result.ErrorKind);
    }

    [Fact]
    public async Task FetchLatestRelease_OnlyPrereleases_ReturnsOnlyPrereleases()
    {
        using var handler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/releases/latest", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            return JsonResponse(HttpStatusCode.OK, """[{"tag_name":"v0.1-alpha","prerelease":true,"draft":false,"assets":[]}]""");
        });
        using var http = new HttpClient(handler);
        using var client = new GitHubReleaseClient(http);

        var result = await client.FetchLatestReleaseAsync(SampleRepo);

        Assert.False(result.IsSuccess);
        Assert.Equal(FetchErrorKind.OnlyPrereleases, result.ErrorKind);
        Assert.Contains("v0.1-alpha", result.ErrorMessage);
    }

    [Fact]
    public async Task FetchLatestRelease_MissingOrPrivateRepo_ReturnsRepoNotFoundOrPrivate()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);
        using var client = new GitHubReleaseClient(http);

        var result = await client.FetchLatestReleaseAsync(SampleRepo);

        Assert.False(result.IsSuccess);
        Assert.Equal(FetchErrorKind.RepoNotFoundOrPrivate, result.ErrorKind);
    }

    [Fact]
    public async Task FetchLatestRelease_RateLimited_ParsesResetHeader()
    {
        var reset = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds();
        using var handler = new StubHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.Forbidden);
            resp.Headers.Add("X-RateLimit-Remaining", "0");
            resp.Headers.Add("X-RateLimit-Reset", reset.ToString());
            return resp;
        });
        using var http = new HttpClient(handler);
        using var client = new GitHubReleaseClient(http);

        var result = await client.FetchLatestReleaseAsync(SampleRepo);

        Assert.False(result.IsSuccess);
        Assert.Equal(FetchErrorKind.RateLimited, result.ErrorKind);
        Assert.NotNull(result.RateLimitResetAt);
        Assert.Equal(0, result.RateLimitRemaining);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}
