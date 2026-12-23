using System.Net;
using System.Text;
using LeLo.Core.Models;
using LeLo.Core.Services;
using Xunit;

namespace LeLo.Core.Tests;

public class AutoUpdateServiceTests : IDisposable
{
    private readonly string _tempDir;

    public AutoUpdateServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"lelo-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task CheckAndAutoDownload_NewerRelease_DownloadsAndTransitionsToReadyToInstall()
    {
        var payloadBytes = Encoding.UTF8.GetBytes("FAKE-SETUP-EXE-PAYLOAD");
        var releaseJson = $$"""
        {
          "tag_name": "v0.2",
          "name": "LeLo v0.2",
          "html_url": "https://github.com/tombytee-lab/LeLo-Lab/releases/tag/v0.2",
          "published_at": "2026-12-23T00:00:00Z",
          "prerelease": false,
          "draft": false,
          "assets": [
            {
              "id": 10,
              "name": "LeLo-v0.2-win-x64-setup.exe",
              "browser_download_url": "https://downloads.test/LeLo-v0.2-win-x64-setup.exe",
              "size": {{payloadBytes.Length}},
              "download_count": 1,
              "content_type": "application/octet-stream"
            },
            {
              "id": 11,
              "name": "LeLo-v0.2-win-x64-portable.exe",
              "browser_download_url": "https://downloads.test/LeLo-v0.2-win-x64-portable.exe",
              "size": 10,
              "download_count": 1,
              "content_type": "application/octet-stream"
            }
          ]
        }
        """;

        using var apiHandler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
        });
        using var dlHandler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payloadBytes)
        });
        using var apiHttp = new HttpClient(apiHandler);
        using var dlHttp = new HttpClient(dlHandler);
        using var releaseClient = new GitHubReleaseClient(apiHttp);

        var store = new UpdateStateStore(Path.Combine(_tempDir, "state.json"));
        var system = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.X64, InstallMode.Installed);
        using var updater = new AutoUpdateService(system, "v0.1", releaseClient, dlHttp, store, Path.Combine(_tempDir, "updates"));

        var state = await updater.CheckAndAutoDownloadAsync(isBackgroundCheck: true);

        Assert.Equal(UpdateStatus.ReadyToInstall, state.Status);
        Assert.True(state.CanInstallNow);
        Assert.Equal("v0.2", state.LatestTag);
        Assert.True(File.Exists(state.DownloadedFilePath));
        Assert.Equal(payloadBytes, await File.ReadAllBytesAsync(state.DownloadedFilePath!));
    }

    [Fact]
    public async Task CheckAndAutoDownload_BootstrapNoReleases_ReturnsNoReleaseYet()
    {
        using var apiHandler = new StubHandler(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/releases/latest", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]", Encoding.UTF8, "application/json") });
        using var apiHttp = new HttpClient(apiHandler);
        using var dlHttp = new HttpClient();
        using var releaseClient = new GitHubReleaseClient(apiHttp);

        var store = new UpdateStateStore(Path.Combine(_tempDir, "bootstrap.json"));
        var system = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.X64, InstallMode.Portable);
        using var updater = new AutoUpdateService(system, "v0.1", releaseClient, dlHttp, store, Path.Combine(_tempDir, "updates"));

        var state = await updater.CheckAndAutoDownloadAsync(isBackgroundCheck: true);

        Assert.Equal(UpdateStatus.NoReleaseYet, state.Status);
        Assert.False(state.CanInstallNow);
    }

    [Fact]
    public void ConsumePostUpdateConfirmation_ShowsOnceAfterPendingTargetReached()
    {
        var statePath = Path.Combine(_tempDir, "post-update.json");
        var store = new UpdateStateStore(statePath);
        store.Save(new PersistedUpdateState
        {
            PendingTargetTag = "v0.2",
            PreviousTag = "v0.1",
            LastSeenTag = "v0.1",
            ConfirmationShown = false
        });

        var system = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.X64, InstallMode.Installed);
        using var updater = new AutoUpdateService(system, "v0.2", stateStore: store, updatesDirectory: Path.Combine(_tempDir, "updates"));

        var first = updater.ConsumePostUpdateConfirmation();
        Assert.NotNull(first);
        Assert.Contains("You are updated", first!.Message);
        Assert.Contains("v0.2", first.Message);

        var second = updater.ConsumePostUpdateConfirmation();
        Assert.Null(second);
    }

    [Fact]
    public void ConsumePostUpdateConfirmation_RecognizesUpdatedFromCliArg()
    {
        var store = new UpdateStateStore(Path.Combine(_tempDir, "arg-update.json"));
        var system = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.X64, InstallMode.Portable);
        using var updater = new AutoUpdateService(system, "v0.3", stateStore: store, updatesDirectory: Path.Combine(_tempDir, "updates"));

        var notice = updater.ConsumePostUpdateConfirmation(["--updated-from", "v0.2"]);

        Assert.NotNull(notice);
        Assert.Contains("You are updated", notice!.Message);
        Assert.Contains("v0.3", notice.Message);
        Assert.Contains("v0.2", notice.Message);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}
