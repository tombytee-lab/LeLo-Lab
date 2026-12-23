using System.Globalization;

namespace LeLo.Core.Utilities;

public static class ByteFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string FormatSize(long bytes)
    {
        if (bytes < 0) return "—";
        if (bytes == 0) return "0 B";

        double value = bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < Units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{bytes} B"
            : string.Format(CultureInfo.InvariantCulture, value >= 100 ? "{0:0} {1}" : "{0:0.#} {1}", value, Units[unitIndex]);
    }

    public static string FormatCount(int count)
    {
        if (count < 0) return "0";
        if (count >= 1_000_000) return string.Format(CultureInfo.InvariantCulture, "{0:0.#}M", count / 1_000_000d);
        if (count >= 1_000) return string.Format(CultureInfo.InvariantCulture, "{0:0.#}K", count / 1_000d);
        return count.ToString("N0", CultureInfo.InvariantCulture);
    }

    public static string FormatRelativeDate(DateTimeOffset? date, DateTimeOffset? now = null)
    {
        if (date is null) return "Unknown date";
        var current = now ?? DateTimeOffset.UtcNow;
        var span = current - date.Value;

        if (span.TotalSeconds < 60) return "Just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays}d ago";
        if (span.TotalDays < 365) return $"{(int)(span.TotalDays / 30)}mo ago";
        return date.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
    }

    public static string FormatDurationUntil(DateTimeOffset target, DateTimeOffset? now = null)
    {
        var current = now ?? DateTimeOffset.UtcNow;
        var remaining = target - current;
        if (remaining <= TimeSpan.Zero) return "less than a minute";
        if (remaining.TotalMinutes < 1) return $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds))}s";
        if (remaining.TotalHours < 1) return $"{(int)Math.Ceiling(remaining.TotalMinutes)} min";
        var hours = (int)remaining.TotalHours;
        var mins = remaining.Minutes;
        return mins > 0 ? $"{hours}h {mins}m" : $"{hours}h";
    }
}
