using System.Text.RegularExpressions;

namespace LeLo.Core.Services;

public readonly record struct ParsedTagVersion(int[] Numbers, string? Prerelease) : IComparable<ParsedTagVersion>
{
    public bool IsPrerelease => !string.IsNullOrEmpty(Prerelease);

    public int CompareTo(ParsedTagVersion other)
    {
        var maxLen = Math.Max(Numbers.Length, other.Numbers.Length);
        for (var i = 0; i < maxLen; i++)
        {
            var left = i < Numbers.Length ? Numbers[i] : 0;
            var right = i < other.Numbers.Length ? other.Numbers[i] : 0;
            var cmp = left.CompareTo(right);
            if (cmp != 0) return cmp;
        }

        // Stable release beats prerelease with identical numeric segments
        if (IsPrerelease && !other.IsPrerelease) return -1;
        if (!IsPrerelease && other.IsPrerelease) return 1;
        if (!IsPrerelease && !other.IsPrerelease) return 0;

        return string.Compare(Prerelease, other.Prerelease, StringComparison.OrdinalIgnoreCase);
    }
}

public static partial class VersionComparer
{
    [GeneratedRegex(@"^(?:[vV]|release[-_/]?|ver(?:sion)?[-_/\s]?)?(?<nums>\d+(?:\.\d+){0,3})(?:-(?<pre>[0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex TagRegex();

    public static bool TryParse(string? tag, out ParsedTagVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(tag)) return false;

        var match = TagRegex().Match(tag.Trim());
        if (!match.Success) return false;

        var rawParts = match.Groups["nums"].Value.Split('.');
        var nums = new int[rawParts.Length];
        for (var i = 0; i < rawParts.Length; i++)
        {
            if (!int.TryParse(rawParts[i], out var value) || value < 0)
            {
                return false;
            }
            nums[i] = value;
        }

        var pre = match.Groups["pre"].Success ? match.Groups["pre"].Value : null;
        version = new ParsedTagVersion(nums, pre);
        return true;
    }

    public static string NormalizeTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return string.Empty;
        var trimmed = tag.Trim().Split('+', 2)[0];
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            return "v" + trimmed[1..];
        }
        return TryParse(trimmed, out _) ? "v" + trimmed : trimmed;
    }

    public static int Compare(string? leftTag, string? rightTag)
    {
        var leftOk = TryParse(leftTag, out var left);
        var rightOk = TryParse(rightTag, out var right);

        if (leftOk && rightOk)
        {
            return left.CompareTo(right);
        }

        return string.Compare(NormalizeTag(leftTag), NormalizeTag(rightTag), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsNewer(string? candidateTag, string? currentTag)
    {
        if (string.IsNullOrWhiteSpace(candidateTag)) return false;
        if (string.IsNullOrWhiteSpace(currentTag)) return true;

        var candOk = TryParse(candidateTag, out var cand);
        var currOk = TryParse(currentTag, out var curr);

        if (candOk && currOk)
        {
            return cand.CompareTo(curr) > 0;
        }

        return !string.Equals(NormalizeTag(candidateTag), NormalizeTag(currentTag), StringComparison.OrdinalIgnoreCase);
    }
}
