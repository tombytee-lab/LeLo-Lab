namespace LeLo.Core.Models;

public sealed record ReleaseAsset(
    long Id,
    string Name,
    string BrowserDownloadUrl,
    long Size,
    int DownloadCount,
    string ContentType);

public sealed record ReleaseInfo(
    RepoIdentifier Repo,
    string TagName,
    string Name,
    DateTimeOffset? PublishedAt,
    string HtmlUrl,
    bool IsPrerelease,
    bool IsDraft,
    IReadOnlyList<ReleaseAsset> Assets)
{
    public string DisplayTitle => string.IsNullOrWhiteSpace(Name) ? TagName : Name;
}
