namespace LeLo.Core.Models;

public sealed record RepoIdentifier(string Owner, string Name)
{
    public string FullName => $"{Owner}/{Name}";
    public string HtmlUrl => $"https://github.com/{Owner}/{Name}";
    public string ReleasesUrl => $"https://github.com/{Owner}/{Name}/releases";
    public string LatestReleaseApiUrl => $"{AppConstants.GitHubApiBaseUrl}/repos/{Owner}/{Name}/releases/latest";
    public string ReleasesApiUrl => $"{AppConstants.GitHubApiBaseUrl}/repos/{Owner}/{Name}/releases?per_page=10";
}
