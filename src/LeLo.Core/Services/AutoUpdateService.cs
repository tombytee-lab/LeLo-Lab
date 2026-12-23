using System.Diagnostics;
using System.Text;
using LeLo.Core.Models;
using LeLo.Core.Utilities;

namespace LeLo.Core.Services;

public sealed class AutoUpdateService : IDisposable
{
    private readonly GitHubReleaseClient _releaseClient;
    private readonly HttpClient _downloadClient;
    private readonly bool _ownsClients;
    private readonly UpdateStateStore _stateStore;
    private readonly SystemProfile _system;
    private readonly string _currentTag;
    private readonly string _updatesDirectory;
    private readonly RepoIdentifier _officialRepo;
    private readonly SemaphoreSlim _checkLock = new(1, 1);

    private bool _hasLaunchedInstaller;

    public UpdateState CurrentState { get; private set; }
    public event EventHandler<UpdateState>? StateChanged;

    public AutoUpdateService(
        SystemProfile system,
        string? currentTag = null,
        GitHubReleaseClient? releaseClient = null,
        HttpClient? downloadClient = null,
        UpdateStateStore? stateStore = null,
        string? updatesDirectory = null,
        RepoIdentifier? officialRepo = null)
    {
        _system = system;
        _currentTag = VersionComparer.NormalizeTag(currentTag ?? AppConstants.GetCurrentTag());
        _stateStore = stateStore ?? new UpdateStateStore();
        _updatesDirectory = updatesDirectory ?? AppConstants.GetUpdatesDirectory();
        _officialRepo = officialRepo ?? new RepoIdentifier(AppConstants.OfficialRepoOwner, AppConstants.OfficialRepoName);

        if (releaseClient is null && downloadClient is null)
        {
            _downloadClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            _downloadClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppConstants.UserAgent);
            _releaseClient = new GitHubReleaseClient();
            _ownsClients = true;
        }
        else
        {
            _releaseClient = releaseClient ?? new GitHubReleaseClient();
            _downloadClient = downloadClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            if (!_downloadClient.DefaultRequestHeaders.UserAgent.Any())
            {
                _downloadClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppConstants.UserAgent);
            }
            _ownsClients = false;
        }

        CurrentState = new UpdateState(
            UpdateStatus.Idle,
            _currentTag,
            null,
            null,
            null,
            _system.InstallMode == InstallMode.Installed,
            string.Empty);
    }

    public string CurrentTag => _currentTag;
    public bool IsReadyToInstall => CurrentState.CanInstallNow;
    public bool HasLaunchedInstaller => _hasLaunchedInstaller;

    /// <summary>
    /// Detects if this launch happened immediately after an automatic update and clears the pending marker.
    /// </summary>
    public PostUpdateNotice? ConsumePostUpdateConfirmation(string[]? commandLineArgs = null)
    {
        var persisted = _stateStore.Load();
        string? updatedFromArg = ExtractUpdatedFromArg(commandLineArgs);

        PostUpdateNotice? notice = null;

        if (!string.IsNullOrWhiteSpace(updatedFromArg) &&
            VersionComparer.IsNewer(_currentTag, updatedFromArg))
        {
            var prev = VersionComparer.NormalizeTag(updatedFromArg);
            notice = new PostUpdateNotice(
                prev,
                _currentTag,
                $"You are updated — running LeLo {_currentTag} (updated from {prev}).");
        }
        else if (!string.IsNullOrWhiteSpace(persisted.PendingTargetTag) &&
                 !persisted.ConfirmationShown &&
                 VersionComparer.Compare(_currentTag, persisted.PendingTargetTag) >= 0)
        {
            var prev = string.IsNullOrWhiteSpace(persisted.PreviousTag)
                ? "the previous version"
                : VersionComparer.NormalizeTag(persisted.PreviousTag);

            notice = new PostUpdateNotice(
                prev,
                _currentTag,
                string.IsNullOrWhiteSpace(persisted.PreviousTag)
                    ? $"You are updated — running LeLo {_currentTag}."
                    : $"You are updated — running LeLo {_currentTag} (updated from {prev}).");
        }

        if (notice is not null)
        {
            CleanupDownloadedFile(persisted.PendingFilePath);
            _stateStore.Save(new PersistedUpdateState
            {
                LastSeenTag = _currentTag,
                PreviousTag = notice.PreviousTag,
                ConfirmationShown = true
            });
        }
        else if (!string.Equals(persisted.LastSeenTag, _currentTag, StringComparison.OrdinalIgnoreCase))
        {
            _stateStore.Save(persisted with { LastSeenTag = _currentTag });
        }

        return notice;
    }

    /// <summary>
    /// Checks the official LeLo repository for a newer release and automatically downloads it in the background.
    /// Never throws; errors stay isolated to the updater state so the main fetcher is never blocked.
    /// </summary>
    public async Task<UpdateState> CheckAndAutoDownloadAsync(bool isBackgroundCheck, CancellationToken cancellationToken = default)
    {
        if (!await _checkLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return CurrentState;
        }

        try
        {
            if (CurrentState.CanInstallNow && File.Exists(CurrentState.DownloadedFilePath))
            {
                return CurrentState;
            }

            SetState(CurrentState with
            {
                Status = UpdateStatus.Checking,
                Message = "Checking for updates...",
                IsSilentError = false
            });

            var result = await _releaseClient.FetchLatestReleaseAsync(_officialRepo, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess || result.Release is null)
            {
                if (result.ErrorKind is FetchErrorKind.NoReleases or FetchErrorKind.OnlyPrereleases)
                {
                    var bootstrapMsg = result.ErrorKind == FetchErrorKind.OnlyPrereleases
                        ? $"Bootstrap state: only pre-releases published so far (current: {_currentTag})."
                        : $"Bootstrap state: no published release on LeLo-Lab yet (current: {_currentTag}).";

                    return SetState(new UpdateState(
                        UpdateStatus.NoReleaseYet,
                        _currentTag,
                        null,
                        null,
                        null,
                        _system.InstallMode == InstallMode.Installed,
                        bootstrapMsg,
                        isBackgroundCheck));
                }

                return SetState(new UpdateState(
                    UpdateStatus.Error,
                    _currentTag,
                    null,
                    null,
                    null,
                    _system.InstallMode == InstallMode.Installed,
                    result.ErrorTitle,
                    isBackgroundCheck));
            }

            var remoteRelease = result.Release;
            var remoteTag = VersionComparer.NormalizeTag(remoteRelease.TagName);

            if (!VersionComparer.IsNewer(remoteTag, _currentTag))
            {
                return SetState(new UpdateState(
                    UpdateStatus.UpToDate,
                    _currentTag,
                    remoteTag,
                    null,
                    null,
                    _system.InstallMode == InstallMode.Installed,
                    $"You are updated — LeLo {_currentTag} is the latest version."));
            }

            var asset = AssetClassifier.SelectUpdateAsset(remoteRelease.Assets, _system);
            if (asset is null)
            {
                return SetState(new UpdateState(
                    UpdateStatus.Error,
                    _currentTag,
                    remoteTag,
                    null,
                    null,
                    _system.InstallMode == InstallMode.Installed,
                    $"Update {remoteTag} was found, but no compatible Windows file is attached yet.",
                    isBackgroundCheck));
            }

            SetState(new UpdateState(
                UpdateStatus.Downloading,
                _currentTag,
                remoteTag,
                null,
                asset.Asset.Name,
                asset.Kind == AssetKind.Installer,
                $"Downloading LeLo {remoteTag} ({ByteFormatter.FormatSize(asset.Asset.Size)})..."));

            var downloadedPath = await DownloadUpdateAssetAsync(asset.Asset, remoteTag, cancellationToken).ConfigureAwait(false);

            return SetState(new UpdateState(
                UpdateStatus.ReadyToInstall,
                _currentTag,
                remoteTag,
                downloadedPath,
                asset.Asset.Name,
                asset.Kind == AssetKind.Installer,
                $"LeLo {remoteTag} is downloaded and ready — click Install Update or close LeLo to install automatically."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CurrentState;
        }
        catch (Exception ex)
        {
            return SetState(new UpdateState(
                UpdateStatus.Error,
                _currentTag,
                CurrentState.LatestTag,
                null,
                null,
                _system.InstallMode == InstallMode.Installed,
                $"Update download failed: {ex.Message}",
                isBackgroundCheck));
        }
        finally
        {
            _checkLock.Release();
        }
    }

    /// <summary>
    /// Starts the automatic installer or portable swapper in a detached process that waits for this PID to exit.
    /// </summary>
    public bool TryLaunchPendingInstall(bool relaunchAfterInstall, string? currentExecutablePath = null, int? currentPid = null)
    {
        if (_hasLaunchedInstaller || !CurrentState.CanInstallNow) return false;
        if (string.IsNullOrWhiteSpace(CurrentState.DownloadedFilePath) || !File.Exists(CurrentState.DownloadedFilePath))
        {
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var targetTag = CurrentState.LatestTag ?? string.Empty;
            var filePath = CurrentState.DownloadedFilePath;
            var exePath = currentExecutablePath ?? Environment.ProcessPath;
            var pid = currentPid ?? Environment.ProcessId;

            if (string.IsNullOrWhiteSpace(exePath))
            {
                return false;
            }

            // Persist update expectation BEFORE exiting so next launch always shows "You are updated"
            _stateStore.Save(new PersistedUpdateState
            {
                PendingTargetTag = targetTag,
                PreviousTag = _currentTag,
                LastSeenTag = _currentTag,
                PendingFilePath = filePath,
                TriggeredAtUtc = DateTimeOffset.UtcNow,
                ConfirmationShown = false
            });

            var scriptPath = Path.Combine(_updatesDirectory, $"apply-update-{Guid.NewGuid():N}.ps1");
            Directory.CreateDirectory(_updatesDirectory);

            var scriptContent = BuildWindowsUpdaterScript(
                pid,
                filePath,
                exePath,
                _currentTag,
                CurrentState.IsInstallerAsset,
                relaunchAfterInstall);

            File.WriteAllText(scriptPath, scriptContent, Encoding.UTF8);

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            Process.Start(startInfo);
            _hasLaunchedInstaller = true;

            SetState(CurrentState with
            {
                Status = UpdateStatus.Installing,
                Message = $"Installing LeLo {targetTag}..."
            });

            return true;
        }
        catch (Exception ex)
        {
            SetState(CurrentState with
            {
                Status = UpdateStatus.Error,
                Message = $"Could not start automatic update: {ex.Message}",
                IsSilentError = false
            });
            return false;
        }
    }

    private async Task<string> DownloadUpdateAssetAsync(ReleaseAsset asset, string tag, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_updatesDirectory);

        var safeFileName = $"{VersionComparer.NormalizeTag(tag)}-{Path.GetFileName(asset.Name)}";
        var finalPath = Path.Combine(_updatesDirectory, safeFileName);
        var partPath = finalPath + ".part";

        // Reuse already downloaded verified file
        if (File.Exists(finalPath) && (asset.Size <= 0 || new FileInfo(finalPath).Length == asset.Size))
        {
            return finalPath;
        }

        if (File.Exists(partPath))
        {
            File.Delete(partPath);
        }

        using (var response = await _downloadClient.GetAsync(asset.BrowserDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var target = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        if (asset.Size > 0)
        {
            var downloadedSize = new FileInfo(partPath).Length;
            if (downloadedSize != asset.Size)
            {
                File.Delete(partPath);
                throw new IOException($"Incomplete download ({downloadedSize} of {asset.Size} bytes).");
            }
        }

        File.Move(partPath, finalPath, overwrite: true);
        return finalPath;
    }

    internal static string BuildWindowsUpdaterScript(
        int parentPid,
        string downloadedFilePath,
        string currentExePath,
        string previousTag,
        bool isInstaller,
        bool relaunchAfterInstall)
    {
        static string EscapePs(string s) => s.Replace("'", "''");

        var dl = EscapePs(downloadedFilePath);
        var exe = EscapePs(currentExePath);
        var prev = EscapePs(previousTag);
        var appDir = EscapePs(Path.GetDirectoryName(currentExePath) ?? string.Empty);
        var relaunchFlag = relaunchAfterInstall ? "$true" : "$false";

        if (isInstaller)
        {
            var isMsi = downloadedFilePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            var installCommand = isMsi
                ? $"Start-Process -FilePath 'msiexec.exe' -ArgumentList '/i', '{dl}', '/qn', '/norestart' -Wait"
                : $"Start-Process -FilePath '{dl}' -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS' -Wait";

            return $$"""
$ErrorActionPreference = 'SilentlyContinue'
$parentPid = {{parentPid}}
$dlPath = '{{dl}}'
$exePath = '{{exe}}'
$prevTag = '{{prev}}'
$relaunch = {{relaunchFlag}}

for ($i = 0; $i -lt 120; $i++) {
    if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 250
}
Start-Sleep -Milliseconds 400

{{installCommand}}

if ($relaunch -and (Test-Path $exePath)) {
    Start-Process -FilePath $exePath -ArgumentList '--updated-from', $prevTag
}

Remove-Item -LiteralPath $dlPath -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
""";
        }

        // Portable replacement (supports single-file .exe and .zip)
        var isZip = downloadedFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var replaceBlock = isZip
            ? $$"""
$extractDir = Join-Path ([System.IO.Path]::GetTempPath()) ("lelo-extract-" + [System.Guid]::NewGuid().ToString('N'))
Expand-Archive -LiteralPath $dlPath -DestinationPath $extractDir -Force
$newExe = Get-ChildItem -Path $extractDir -Filter '*.exe' -Recurse | Select-Object -First 1
if ($newExe) {
    Copy-Item -Path $extractDir\* -Destination '{{appDir}}' -Recurse -Force
}
Remove-Item -LiteralPath $extractDir -Recurse -Force -ErrorAction SilentlyContinue
"""
            : """
for ($attempt = 0; $attempt -lt 30; $attempt++) {
    try {
        Copy-Item -LiteralPath $dlPath -Destination $exePath -Force -ErrorAction Stop
        break
    } catch {
        Start-Sleep -Milliseconds 300
    }
}
""";

        return $$"""
$ErrorActionPreference = 'SilentlyContinue'
$parentPid = {{parentPid}}
$dlPath = '{{dl}}'
$exePath = '{{exe}}'
$prevTag = '{{prev}}'
$relaunch = {{relaunchFlag}}

for ($i = 0; $i -lt 120; $i++) {
    if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 250
}
Start-Sleep -Milliseconds 350

{{replaceBlock}}

if ($relaunch -and (Test-Path $exePath)) {
    Start-Process -FilePath $exePath -ArgumentList '--updated-from', $prevTag
}

Remove-Item -LiteralPath $dlPath -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue
""";
    }

    private static string? ExtractUpdatedFromArg(string[]? args)
    {
        if (args is null || args.Length == 0) return null;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], AppConstants.UpdatedFromArg, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static void CleanupDownloadedFile(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Safe ignore
        }
    }

    private UpdateState SetState(UpdateState state)
    {
        CurrentState = state;
        StateChanged?.Invoke(this, state);
        return state;
    }

    public void Dispose()
    {
        _checkLock.Dispose();
        if (_ownsClients)
        {
            _releaseClient.Dispose();
            _downloadClient.Dispose();
        }
    }
}
