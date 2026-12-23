using System.Reflection;

namespace LeLo.Core;

public static class AppConstants
{
    public const string AppName = "LeLo";
    public const string OfficialRepoOwner = "tombytee-lab";
    public const string OfficialRepoName = "LeLo-Lab";
    public const string OfficialRepoFullName = "tombytee-lab/LeLo-Lab";
    public const string OfficialRepoUrl = "https://github.com/tombytee-lab/LeLo-Lab";
    public const string OfficialReleasesUrl = "https://github.com/tombytee-lab/LeLo-Lab/releases";
    public const string GitHubApiBaseUrl = "https://api.github.com";

    public const string DefaultFallbackVersionTag = "v0.1";
    public const string InstallMarkerFileName = ".lelo-installed";
    public const string InnoUninstallerFileName = "unins000.exe";
    public const string UpdatedFromArg = "--updated-from";

    public static string UserAgent => $"{AppName}/{GetCurrentTag()} (+{OfficialRepoUrl})";

    /// <summary>
    /// Reads the build-injected version tag from the entry assembly so app version and GitHub tag stay in sync.
    /// </summary>
    public static string GetCurrentTag(Assembly? assembly = null)
    {
        var target = assembly ?? Assembly.GetEntryAssembly() ?? typeof(AppConstants).Assembly;
        var infoAttr = target.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoAttr))
        {
            var cleaned = infoAttr.Split('+', 2)[0].Trim();
            if (!string.IsNullOrWhiteSpace(cleaned))
            {
                return cleaned.StartsWith('v') || cleaned.StartsWith('V')
                    ? "v" + cleaned[1..]
                    : "v" + cleaned;
            }
        }

        var ver = target.GetName().Version;
        if (ver is not null && (ver.Major > 0 || ver.Minor > 0 || ver.Build > 0))
        {
            return ver.Build > 0
                ? $"v{ver.Major}.{ver.Minor}.{ver.Build}"
                : $"v{ver.Major}.{ver.Minor}";
        }

        return DefaultFallbackVersionTag;
    }

    public static string GetAppDataDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }
        return Path.Combine(localAppData, AppName);
    }

    public static string GetUpdatesDirectory() => Path.Combine(GetAppDataDirectory(), "updates");

    public static string GetUpdateStateFilePath() => Path.Combine(GetAppDataDirectory(), "update-state.json");
}
