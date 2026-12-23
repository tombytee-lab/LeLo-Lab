namespace LeLo.Core.Models;

public enum AssetKind
{
    Installer,
    Portable,
    WindowsOther,
    OtherPlatform,
    ChecksumOrMetadata,
    Source,
    Other
}

public enum AssetPlatform
{
    Windows,
    Linux,
    MacOs,
    Android,
    Ios,
    Other,
    Unknown
}

public sealed record ClassifiedAsset(
    ReleaseAsset Asset,
    AssetKind Kind,
    AssetPlatform Platform,
    CpuArch Architecture,
    string FormatLabel,
    int Score,
    bool IsCompatibleWithHost,
    string ClassificationNote)
{
    public string PlatformLabel => Platform switch
    {
        AssetPlatform.Windows => "Windows",
        AssetPlatform.Linux => "Linux",
        AssetPlatform.MacOs => "macOS",
        AssetPlatform.Android => "Android",
        AssetPlatform.Ios => "iOS",
        AssetPlatform.Other => "Other OS",
        _ => "Generic"
    };

    public string ArchitectureLabel => Architecture switch
    {
        CpuArch.X64 => "x64",
        CpuArch.Arm64 => "ARM64",
        CpuArch.X86 => "x86",
        _ => "Universal"
    };

    public string KindLabel => Kind switch
    {
        AssetKind.Installer => "Installer",
        AssetKind.Portable => "Portable",
        AssetKind.WindowsOther => "Windows",
        AssetKind.OtherPlatform => PlatformLabel,
        AssetKind.ChecksumOrMetadata => "Metadata",
        AssetKind.Source => "Source",
        _ => "File"
    };
}

public sealed record PrioritizedAssets(
    ClassifiedAsset? PrimaryInstaller,
    ClassifiedAsset? SecondaryPortable,
    IReadOnlyList<ClassifiedAsset> FallbackAssets,
    string? RecommendationNote);
