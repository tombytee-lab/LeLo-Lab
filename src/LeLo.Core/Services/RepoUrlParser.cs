using System.Text.RegularExpressions;
using LeLo.Core.Models;

namespace LeLo.Core.Services;

public static partial class RepoUrlParser
{
    private static readonly HashSet<string> ReservedOwners = new(StringComparer.OrdinalIgnoreCase)
    {
        "settings", "explore", "topics", "trending", "collections", "events",
        "sponsors", "features", "enterprise", "pricing", "login", "signup",
        "join", "about", "security", "search", "marketplace", "notifications",
        "new", "organizations", "orgs", "apps", "gist"
    };

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerRegex();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex RepoNameRegex();

    [GeneratedRegex(@"^git@github\.com:(?<owner>[^/\s]+)/(?<repo>[^/\s]+?)(?:\.git)?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SshRegex();

    public static bool TryParse(string? input, out RepoIdentifier? repo, out string errorMessage)
    {
        repo = null;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            errorMessage = "Enter a GitHub repository URL or owner/repo (for example, obsproject/obs-studio).";
            return false;
        }

        var raw = input.Trim().Trim('"', '\'');

        // Handle SSH clone URLs: git@github.com:owner/repo.git
        var sshMatch = SshRegex().Match(raw);
        if (sshMatch.Success)
        {
            return ValidatePair(sshMatch.Groups["owner"].Value, sshMatch.Groups["repo"].Value, out repo, out errorMessage);
        }

        // Handle full HTTP(S) URLs or schemeless github.com/... URLs
        if (raw.Contains("github.com", StringComparison.OrdinalIgnoreCase) || raw.Contains("://", StringComparison.Ordinal))
        {
            var candidate = raw.Contains("://", StringComparison.Ordinal) ? raw : "https://" + raw;
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            {
                errorMessage = "That doesn't look like a valid GitHub URL. Use https://github.com/owner/repo or owner/repo.";
                return false;
            }

            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "Only GitHub HTTP/HTTPS URLs, SSH URLs, or owner/repo names are supported.";
                return false;
            }

            var host = uri.Host;
            if (!string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(host, "www.github.com", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = $"Only GitHub repositories are supported (got host '{host}').";
                return false;
            }

            var segments = uri.AbsolutePath
                .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (segments.Length < 2)
            {
                errorMessage = "The GitHub URL is missing the repository name. Use https://github.com/owner/repo.";
                return false;
            }

            return ValidatePair(segments[0], segments[1], out repo, out errorMessage);
        }

        // Handle shorthand owner/repo (optionally with trailing .git or extra path like /releases)
        var cleaned = raw.Trim('/');
        if (cleaned.Contains(' ') || cleaned.Contains('\\'))
        {
            errorMessage = "Repository names cannot contain spaces or backslashes. Use owner/repo.";
            return false;
        }

        var parts = cleaned.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            errorMessage = "Please enter both owner and repository name (for example, ShareX/ShareX).";
            return false;
        }

        if (parts.Length > 2 && !IsAllowedExtraSegment(parts[2]))
        {
            errorMessage = "Please enter a valid GitHub repository URL or owner/repo format.";
            return false;
        }

        return ValidatePair(parts[0], parts[1], out repo, out errorMessage);
    }

    private static bool IsAllowedExtraSegment(string segment) =>
        segment.Equals("releases", StringComparison.OrdinalIgnoreCase) ||
        segment.Equals("tags", StringComparison.OrdinalIgnoreCase) ||
        segment.Equals("latest", StringComparison.OrdinalIgnoreCase);

    private static bool ValidatePair(string rawOwner, string rawRepo, out RepoIdentifier? repo, out string errorMessage)
    {
        repo = null;
        errorMessage = string.Empty;

        var owner = rawOwner.Trim();
        var name = rawRepo.Trim();

        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(name))
        {
            errorMessage = "Both the repository owner and name are required.";
            return false;
        }

        if (ReservedOwners.Contains(owner))
        {
            errorMessage = $"'{owner}' is a reserved GitHub path, not a repository owner.";
            return false;
        }

        if (!OwnerRegex().IsMatch(owner))
        {
            errorMessage = $"'{owner}' is not a valid GitHub username or organization name.";
            return false;
        }

        if (!RepoNameRegex().IsMatch(name) || name is "." or "..")
        {
            errorMessage = $"'{name}' is not a valid GitHub repository name.";
            return false;
        }

        repo = new RepoIdentifier(owner, name);
        return true;
    }
}
