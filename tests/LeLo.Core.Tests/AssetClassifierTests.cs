using LeLo.Core.Models;
using LeLo.Core.Services;
using Xunit;

namespace LeLo.Core.Tests;

public class AssetClassifierTests
{
    private static ReleaseAsset MakeAsset(string name, long size = 10_000_000, long id = 1) =>
        new(id, name, $"https://github.com/example/app/releases/download/v1/{name}", size, 100, "application/octet-stream");

    [Fact]
    public void Prioritize_LeLoOwnRelease_SelectsInstallerFirstAndPortableSecond()
    {
        var system = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.X64, InstallMode.Installed);
        var assets = new[]
        {
            MakeAsset("LeLo-v0.2-win-x64-portable.exe", id: 1),
            MakeAsset("LeLo-v0.2-win-x64-setup.exe", id: 2),
            MakeAsset("checksums.txt", id: 3)
        };

        var result = AssetClassifier.Prioritize(assets, system);

        Assert.NotNull(result.PrimaryInstaller);
        Assert.Equal("LeLo-v0.2-win-x64-setup.exe", result.PrimaryInstaller!.Asset.Name);
        Assert.NotNull(result.SecondaryPortable);
        Assert.Equal("LeLo-v0.2-win-x64-portable.exe", result.SecondaryPortable!.Asset.Name);
        Assert.Single(result.FallbackAssets);
        Assert.Equal("checksums.txt", result.FallbackAssets[0].Asset.Name);
    }

    [Fact]
    public void Prioritize_MultiPlatformRelease_IgnoresMacLinuxAndMatchesHostArch()
    {
        var system = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.X64, InstallMode.Portable);
        var assets = new[]
        {
            MakeAsset("MyApp-1.0-darwin-arm64.dmg", id: 1),
            MakeAsset("MyApp-1.0-linux-x86_64.AppImage", id: 2),
            MakeAsset("MyApp-1.0-win-arm64-setup.exe", id: 3),
            MakeAsset("MyApp-1.0-win-x64-setup.exe", id: 4),
            MakeAsset("MyApp-1.0-win-x64-portable.zip", id: 5),
            MakeAsset("MyApp-1.0-win-x86-setup.exe", id: 6),
            MakeAsset("MyApp-1.0-win-x64-setup.exe.sha256", id: 7),
            MakeAsset("source-code.tar.gz", id: 8)
        };

        var result = AssetClassifier.Prioritize(assets, system);

        Assert.Equal("MyApp-1.0-win-x64-setup.exe", result.PrimaryInstaller?.Asset.Name);
        Assert.Equal("MyApp-1.0-win-x64-portable.zip", result.SecondaryPortable?.Asset.Name);
        Assert.Equal(6, result.FallbackAssets.Count);
        Assert.DoesNotContain(result.FallbackAssets, a => a.Asset.Name == "MyApp-1.0-win-x64-setup.exe");
        Assert.DoesNotContain(result.FallbackAssets, a => a.Asset.Name == "MyApp-1.0-win-x64-portable.zip");
    }

    [Fact]
    public void Prioritize_ElectronWin32Naming_DetectsX64AndArm64Correctly()
    {
        var system = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.Arm64, InstallMode.Installed);
        var assets = new[]
        {
            MakeAsset("Tool-win32-x64-setup.exe", id: 1),
            MakeAsset("Tool-win32-arm64-setup.exe", id: 2),
            MakeAsset("Tool-win32-arm64-portable.zip", id: 3)
        };

        var result = AssetClassifier.Prioritize(assets, system);

        Assert.Equal("Tool-win32-arm64-setup.exe", result.PrimaryInstaller?.Asset.Name);
        Assert.Equal("Tool-win32-arm64-portable.zip", result.SecondaryPortable?.Asset.Name);
    }

    [Fact]
    public void SelectUpdateAsset_PrefersMatchingInstallMode()
    {
        var assets = new[]
        {
            MakeAsset("LeLo-v0.2-win-x64-setup.exe", id: 1),
            MakeAsset("LeLo-v0.2-win-x64-portable.exe", id: 2)
        };

        var installedSys = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.X64, InstallMode.Installed);
        var portableSys = new SystemProfile("Windows 11", "10.0.22631", 22631, CpuArch.X64, InstallMode.Portable);

        Assert.Equal("LeLo-v0.2-win-x64-setup.exe", AssetClassifier.SelectUpdateAsset(assets, installedSys)?.Asset.Name);
        Assert.Equal("LeLo-v0.2-win-x64-portable.exe", AssetClassifier.SelectUpdateAsset(assets, portableSys)?.Asset.Name);
    }

    [Fact]
    public void Prioritize_PortableOnly_SetsNoteAndLeavesInstallerNull()
    {
        var system = new SystemProfile("Windows 10", "10.0.19045", 19045, CpuArch.X64, InstallMode.Portable);
        var assets = new[]
        {
            MakeAsset("Utility-win64-portable.zip", id: 1)
        };

        var result = AssetClassifier.Prioritize(assets, system);

        Assert.Null(result.PrimaryInstaller);
        Assert.Equal("Utility-win64-portable.zip", result.SecondaryPortable?.Asset.Name);
        Assert.False(string.IsNullOrWhiteSpace(result.RecommendationNote));
    }
}
