using System.Text.RegularExpressions;
using LeLo.Core.Models;

namespace LeLo.Core.Services;

public static partial class AssetClassifier
{
    private static readonly string[] MetadataExtensions =
    [
        ".sha256", ".sha512", ".sha1", ".sha384", ".md5", ".sig", ".asc", ".gpg",
        ".blockmap", ".yml", ".yaml", ".json", ".txt", ".pdb", ".xml", ".sbom",
        ".spdx", ".minisig", ".zsync", ".cat", ".cer", ".crt", ".pub", ".sum", ".sums"
    ];

    private static readonly string[] NonWindowsExtensions =
    [
        ".dmg", ".pkg", ".appimage", ".deb", ".rpm", ".flatpak", ".snap",
        ".apk", ".aab", ".ipa", ".run", ".sh", ".tar.xz", ".tar.bz2", ".tar.zst",
        ".tgz", ".txz", ".tbz2", ".whl", ".iso", ".img", ".vdi", ".vmdk"
    ];

    private static readonly string[] InstallerExtensions =
    [
        ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle"
    ];

    private static readonly string[] ArchiveExtensions =
    [
        ".zip", ".7z", ".rar"
    ];

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex TokenSplitRegex();

    public static PrioritizedAssets Prioritize(IReadOnlyList<ReleaseAsset> assets, SystemProfile system)
    {
        if (assets.Count == 0)
        {
            return new PrioritizedAssets(null, null, [], "This release does not contain any downloadable assets.");
        }

        var classified = assets
            .Select(a => Classify(a, system.Architecture))
            .ToList();

        // 1st priority: best compatible Windows installer
        var primaryInstaller = classified
            .Where(a => a.Kind == AssetKind.Installer && a.IsCompatibleWithHost)
            .OrderByDescending(a => a.Score)
            .ThenBy(a => a.Asset.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        // 2nd priority: best compatible Windows portable build
        var secondaryPortable = classified
            .Where(a => a.Kind == AssetKind.Portable && a.IsCompatibleWithHost && a.Asset != primaryInstaller?.Asset)
            .OrderByDescending(a => a.Score)
            .ThenBy(a => a.Asset.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        // Everything else goes into the fallback list without duplicating priority cards
        var fallback = classified
            .Where(a => a.Asset != primaryInstaller?.Asset && a.Asset != secondaryPortable?.Asset)
            .OrderBy(a => FallbackGroupOrder(a))
            .ThenByDescending(a => a.Score)
            .ThenBy(a => a.Asset.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string? note = (primaryInstaller, secondaryPortable) switch
        {
            (not null, not null) => null,
            (null, not null) => $"No Windows installer was found for {system.ArchitectureLabel}. A compatible portable build is ready below.",
            (not null, null) => $"Matched the best Windows installer for {system.ArchitectureLabel}. No separate portable build was published.",
            (null, null) => $"No direct Windows installer or portable match was detected for {system.ArchitectureLabel}. Check the fallback assets below."
        };

        return new PrioritizedAssets(primaryInstaller, secondaryPortable, fallback, note);
    }

    public static ClassifiedAsset Classify(ReleaseAsset asset, CpuArch hostArch)
    {
        var name = asset.Name.Trim();
        var lower = name.ToLowerInvariant();
        var tokens = TokenSplitRegex()
            .Split(lower)
            .Where(t => t.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

        var format = ExtractFormatLabel(lower);
        var arch = DetectAssetArchitecture(lower, tokens);
        var isMetadata = IsMetadata(lower, tokens);
        var isSource = IsSourceArchive(lower, tokens);

        if (isMetadata)
        {
            return new ClassifiedAsset(asset, AssetKind.ChecksumOrMetadata, AssetPlatform.Unknown, arch, format, -500, false, "Verification or metadata file");
        }

        if (isSource)
        {
            return new ClassifiedAsset(asset, AssetKind.Source, AssetPlatform.Unknown, CpuArch.Unknown, format, -450, false, "Source code archive");
        }

        var platform = DetectPlatform(lower, tokens);
        var isWindowsCompatible = IsWindowsCompatible(platform, lower);

        if (!isWindowsCompatible)
        {
            var note = platform == AssetPlatform.Unknown
                ? "Unrecognized platform"
                : $"For {PlatformDisplayName(platform)}";
            return new ClassifiedAsset(asset, AssetKind.OtherPlatform, platform, arch, format, -200, false, note);
        }

        var (archScore, archCompatible, archNote) = ScoreArchitecture(arch, hostArch);
        var kind = DetectWindowsKind(lower, tokens, out var kindScore, out var kindNote);

        var explicitWinBonus = HasAnyToken(tokens, "win", "win32", "win64", "windows", "msvc", "mingw", "w64") ? 20 : 0;
        var penalty = ComputeQualityPenalty(tokens);
        var totalScore = kindScore + archScore + explicitWinBonus - penalty;

        var summaryNote = string.IsNullOrEmpty(archNote) ? kindNote : $"{kindNote} • {archNote}";
        return new ClassifiedAsset(asset, kind, AssetPlatform.Windows, arch, format, totalScore, archCompatible, summaryNote);
    }

    /// <summary>
    /// Selects the single best self-update asset matching the running LeLo install mode and CPU architecture.
    /// </summary>
    public static ClassifiedAsset? SelectUpdateAsset(IReadOnlyList<ReleaseAsset> assets, SystemProfile system)
    {
        var prioritized = Prioritize(assets, system);

        if (system.InstallMode == InstallMode.Installed)
        {
            return prioritized.PrimaryInstaller
                   ?? prioritized.SecondaryPortable;
        }

        // In portable mode prefer a single-file portable .exe first so in-place replacement is seamless
        var portableExe = assets
            .Select(a => Classify(a, system.Architecture))
            .Where(a => a.Kind == AssetKind.Portable && a.IsCompatibleWithHost &&
                        a.Asset.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.Score)
            .FirstOrDefault();

        return portableExe
               ?? prioritized.SecondaryPortable
               ?? prioritized.PrimaryInstaller;
    }

    private static int FallbackGroupOrder(ClassifiedAsset asset)
    {
        if (asset.Platform == AssetPlatform.Windows && asset.IsCompatibleWithHost)
        {
            return asset.Kind switch
            {
                AssetKind.Installer => 0,
                AssetKind.Portable => 1,
                AssetKind.WindowsOther => 2,
                _ => 3
            };
        }

        if (asset.Platform == AssetPlatform.Windows) return 4;
        if (asset.Kind == AssetKind.Other) return 5;
        if (asset.Kind == AssetKind.OtherPlatform) return 6;
        if (asset.Kind == AssetKind.Source) return 7;
        return 8; // Checksum / metadata last
    }

    private static bool IsMetadata(string lower, HashSet<string> tokens)
    {
        if (MetadataExtensions.Any(lower.EndsWith)) return true;
        if (lower.EndsWith(".tar.gz.asc", StringComparison.Ordinal) ||
            lower.EndsWith(".exe.sha256", StringComparison.Ordinal) ||
            lower.EndsWith(".zip.sha256", StringComparison.Ordinal))
        {
            return true;
        }

        return HasAnyToken(tokens, "checksum", "checksums", "sha256sums", "sha512sums", "md5sums", "shasums", "releasenotes", "sbom", "attestation");
    }

    private static bool IsSourceArchive(string lower, HashSet<string> tokens)
    {
        if (lower.Contains("source code", StringComparison.Ordinal) ||
            lower.EndsWith("-src.zip", StringComparison.Ordinal) ||
            lower.EndsWith("-src.tar.gz", StringComparison.Ordinal) ||
            lower.EndsWith("_src.zip", StringComparison.Ordinal) ||
            lower.EndsWith(".src.tar.gz", StringComparison.Ordinal))
        {
            return true;
        }

        return tokens.Contains("source") && (lower.EndsWith(".zip", StringComparison.Ordinal) || lower.EndsWith(".tar.gz", StringComparison.Ordinal));
    }

    private static AssetPlatform DetectPlatform(string lower, HashSet<string> tokens)
    {
        if (InstallerExtensions.Any(lower.EndsWith)) return AssetPlatform.Windows;

        // Check non-Windows platforms first so tokens like "darwin" are never misread as "win"
        if (lower.EndsWith(".dmg", StringComparison.Ordinal) ||
            lower.EndsWith(".pkg", StringComparison.Ordinal) ||
            HasAnyToken(tokens, "macos", "darwin", "osx", "apple", "mac", "cocoa", "dmg"))
        {
            return AssetPlatform.MacOs;
        }

        if (lower.EndsWith(".apk", StringComparison.Ordinal) ||
            lower.EndsWith(".aab", StringComparison.Ordinal) ||
            tokens.Contains("android"))
        {
            return AssetPlatform.Android;
        }

        if (lower.EndsWith(".ipa", StringComparison.Ordinal) || tokens.Contains("ios"))
        {
            return AssetPlatform.Ios;
        }

        if (lower.EndsWith(".appimage", StringComparison.Ordinal) ||
            lower.EndsWith(".deb", StringComparison.Ordinal) ||
            lower.EndsWith(".rpm", StringComparison.Ordinal) ||
            lower.EndsWith(".flatpak", StringComparison.Ordinal) ||
            lower.EndsWith(".snap", StringComparison.Ordinal) ||
            lower.EndsWith(".tar.xz", StringComparison.Ordinal) ||
            lower.EndsWith(".tar.bz2", StringComparison.Ordinal) ||
            lower.EndsWith(".tar.zst", StringComparison.Ordinal) ||
            HasAnyToken(tokens, "linux", "ubuntu", "debian", "fedora", "archlinux", "alpine", "musl", "gnu", "manylinux", "appimage"))
        {
            return AssetPlatform.Linux;
        }

        if (HasAnyToken(tokens, "freebsd", "openbsd", "netbsd", "sunos", "solaris", "chromeos", "raspbian", "haiku"))
        {
            return AssetPlatform.Other;
        }

        if (lower.EndsWith(".exe", StringComparison.Ordinal) ||
            HasAnyToken(tokens, "win", "win32", "win64", "windows", "msvc", "mingw", "w64", "setup", "installer", "portable"))
        {
            return AssetPlatform.Windows;
        }

        // Generic .tar.gz without explicit Windows indicator is almost always Unix/Linux
        if (lower.EndsWith(".tar.gz", StringComparison.Ordinal))
        {
            return AssetPlatform.Linux;
        }

        if (NonWindowsExtensions.Any(lower.EndsWith))
        {
            return AssetPlatform.Other;
        }

        return AssetPlatform.Unknown;
    }

    private static bool IsWindowsCompatible(AssetPlatform platform, string lower)
    {
        if (platform == AssetPlatform.Windows) return true;
        if (platform == AssetPlatform.Unknown && ArchiveExtensions.Any(lower.EndsWith)) return true;
        return false;
    }

    private static CpuArch DetectAssetArchitecture(string lower, HashSet<string> tokens)
    {
        // Check ARM64 and x64 BEFORE win32 (because repos like Electron use "win32-x64" and "win32-arm64")
        if (HasAnyToken(tokens, "arm64", "aarch64", "armv8", "woa") ||
            lower.Contains("arm64", StringComparison.Ordinal) ||
            lower.Contains("aarch64", StringComparison.Ordinal))
        {
            return CpuArch.Arm64;
        }

        if (HasAnyToken(tokens, "x64", "amd64", "win64", "x86_64", "64bit", "64") ||
            lower.Contains("x86_64", StringComparison.Ordinal) ||
            lower.Contains("x86-64", StringComparison.Ordinal) ||
            lower.Contains("64-bit", StringComparison.Ordinal) ||
            lower.Contains("win64", StringComparison.Ordinal))
        {
            return CpuArch.X64;
        }

        if (HasAnyToken(tokens, "x86", "i386", "i486", "i586", "i686", "ia32", "win32", "32bit") ||
            lower.Contains("32-bit", StringComparison.Ordinal) ||
            lower.Contains("win32", StringComparison.Ordinal))
        {
            return CpuArch.X86;
        }

        return CpuArch.Unknown;
    }

    private static (int Score, bool Compatible, string Note) ScoreArchitecture(CpuArch assetArch, CpuArch hostArch)
    {
        if (hostArch == CpuArch.Unknown)
        {
            return assetArch == CpuArch.X64 ? (60, true, "x64") : (40, true, "Compatible");
        }

        if (assetArch == hostArch)
        {
            return (100, true, "Exact arch match");
        }

        if (assetArch == CpuArch.Unknown)
        {
            return (45, true, "Universal / unspecified arch");
        }

        return (hostArch, assetArch) switch
        {
            (CpuArch.Arm64, CpuArch.X64) => (50, true, "Runs via x64 emulation"),
            (CpuArch.Arm64, CpuArch.X86) => (20, true, "Runs via x86 emulation"),
            (CpuArch.X64, CpuArch.X86) => (15, true, "32-bit (WOW64)"),
            (CpuArch.X64, CpuArch.Arm64) => (-150, false, "For ARM64 only"),
            (CpuArch.X86, CpuArch.X64) => (-150, false, "64-bit only"),
            (CpuArch.X86, CpuArch.Arm64) => (-150, false, "ARM64 only"),
            _ => (0, false, "Different arch")
        };
    }

    private static AssetKind DetectWindowsKind(string lower, HashSet<string> tokens, out int score, out string note)
    {
        var isExplicitPortable = HasAnyToken(tokens, "portable", "standalone", "noinstall", "zip", "green") ||
                                 lower.Contains("no-install", StringComparison.Ordinal) ||
                                 lower.Contains("non-install", StringComparison.Ordinal);

        var isExplicitInstaller = HasAnyToken(tokens, "setup", "install", "installer", "nsis", "inno", "wix", "squirrel", "bootstrapper", "webinstaller", "fullsetup");

        var isHelper = HasAnyToken(tokens, "uninstall", "uninstaller", "updater", "patch", "diff", "upgrade");

        if (isHelper)
        {
            score = -80;
            note = "Helper / updater utility";
            return AssetKind.WindowsOther;
        }

        if (InstallerExtensions.Any(lower.EndsWith))
        {
            score = 128;
            note = lower.EndsWith(".msi", StringComparison.Ordinal) ? "MSI installer" : "MSIX/AppX installer";
            return AssetKind.Installer;
        }

        if (lower.EndsWith(".exe", StringComparison.Ordinal))
        {
            if (isExplicitPortable && !isExplicitInstaller)
            {
                score = 125;
                note = "Single-file portable executable";
                return AssetKind.Portable;
            }

            if (isExplicitInstaller)
            {
                score = 132;
                note = "Windows installer";
                return AssetKind.Installer;
            }

            // Plain .exe without portable keyword defaults to Installer slot #1
            score = 105;
            note = "Windows executable";
            return AssetKind.Installer;
        }

        if (ArchiveExtensions.Any(lower.EndsWith))
        {
            if (isExplicitPortable)
            {
                score = lower.EndsWith(".zip", StringComparison.Ordinal) ? 122 : 112;
                note = "Portable archive";
                return AssetKind.Portable;
            }

            if (HasAnyToken(tokens, "win", "win32", "win64", "windows", "msvc", "mingw", "w64"))
            {
                score = lower.EndsWith(".zip", StringComparison.Ordinal) ? 102 : 95;
                note = "Windows archive (portable)";
                return AssetKind.Portable;
            }

            score = 60;
            note = "Archive";
            return AssetKind.WindowsOther;
        }

        score = 20;
        note = "Windows file";
        return AssetKind.WindowsOther;
    }

    private static int ComputeQualityPenalty(HashSet<string> tokens)
    {
        var penalty = 0;
        if (HasAnyToken(tokens, "debug", "dbg", "symbols", "pdb", "trace")) penalty += 40;
        if (HasAnyToken(tokens, "alpha", "beta", "rc", "nightly", "canary", "dev", "preview")) penalty += 12;
        if (HasAnyToken(tokens, "minimal", "lite", "micro", "core", "headless", "cli", "console", "server")) penalty += 10;
        if (HasAnyToken(tokens, "web", "online", "stub", "net")) penalty += 6;
        if (HasAnyToken(tokens, "upgrade", "patch", "delta")) penalty += 30;
        return penalty;
    }

    private static string ExtractFormatLabel(string lower)
    {
        if (lower.EndsWith(".msixbundle", StringComparison.Ordinal)) return "MSIXBUNDLE";
        if (lower.EndsWith(".appxbundle", StringComparison.Ordinal)) return "APPXBUNDLE";
        if (lower.EndsWith(".tar.gz", StringComparison.Ordinal)) return "TAR.GZ";
        if (lower.EndsWith(".tar.xz", StringComparison.Ordinal)) return "TAR.XZ";
        if (lower.EndsWith(".tar.bz2", StringComparison.Ordinal)) return "TAR.BZ2";
        if (lower.EndsWith(".tar.zst", StringComparison.Ordinal)) return "TAR.ZST";
        if (lower.EndsWith(".appimage", StringComparison.Ordinal)) return "APPIMAGE";

        var ext = Path.GetExtension(lower).TrimStart('.');
        return string.IsNullOrWhiteSpace(ext) ? "BIN" : ext.ToUpperInvariant();
    }

    private static string PlatformDisplayName(AssetPlatform platform) => platform switch
    {
        AssetPlatform.Windows => "Windows",
        AssetPlatform.Linux => "Linux",
        AssetPlatform.MacOs => "macOS",
        AssetPlatform.Android => "Android",
        AssetPlatform.Ios => "iOS",
        _ => "other OS"
    };

    private static bool HasAnyToken(HashSet<string> tokens, params string[] candidates)
    {
        foreach (var c in candidates)
        {
            if (tokens.Contains(c)) return true;
        }
        return false;
    }
}
