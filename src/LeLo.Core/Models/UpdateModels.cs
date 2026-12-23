namespace LeLo.Core.Models;

public enum UpdateStatus
{
    Idle,
    Checking,
    UpToDate,
    NoReleaseYet,
    UpdateAvailable,
    Downloading,
    ReadyToInstall,
    Installing,
    Error
}

public sealed record UpdateState(
    UpdateStatus Status,
    string CurrentTag,
    string? LatestTag,
    string? DownloadedFilePath,
    string? DownloadedAssetName,
    bool IsInstallerAsset,
    string Message,
    bool IsSilentError = false)
{
    public bool CanInstallNow => Status == UpdateStatus.ReadyToInstall && !string.IsNullOrWhiteSpace(DownloadedFilePath);
}

public sealed record PersistedUpdateState
{
    public string? PendingTargetTag { get; init; }
    public string? PreviousTag { get; init; }
    public string? LastSeenTag { get; init; }
    public string? PendingFilePath { get; init; }
    public DateTimeOffset? TriggeredAtUtc { get; init; }
    public bool ConfirmationShown { get; init; }
}

public sealed record PostUpdateNotice(
    string PreviousTag,
    string CurrentTag,
    string Message);
