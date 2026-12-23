namespace LeLo.Core.Models;

public enum FetchErrorKind
{
    None,
    InvalidInput,
    RepoNotFoundOrPrivate,
    NoReleases,
    OnlyPrereleases,
    RateLimited,
    NetworkError,
    ApiError
}

public sealed record FetchResult(
    bool IsSuccess,
    ReleaseInfo? Release,
    RepoIdentifier? Repo,
    FetchErrorKind ErrorKind,
    string ErrorTitle,
    string ErrorMessage,
    string? ActionHint = null,
    DateTimeOffset? RateLimitResetAt = null,
    int? RateLimitRemaining = null)
{
    public static FetchResult Success(ReleaseInfo release) =>
        new(true, release, release.Repo, FetchErrorKind.None, string.Empty, string.Empty);

    public static FetchResult Failure(
        FetchErrorKind kind,
        string title,
        string message,
        RepoIdentifier? repo = null,
        string? hint = null,
        DateTimeOffset? rateLimitResetAt = null,
        int? rateLimitRemaining = null) =>
        new(false, null, repo, kind, title, message, hint, rateLimitResetAt, rateLimitRemaining);
}
