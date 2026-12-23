using System.Runtime.InteropServices;
using LeLo.Core.Models;

namespace LeLo.Core.Services;

public static class SystemDetector
{
    public static SystemProfile Detect(string? baseDirectory = null)
    {
        var arch = DetectArchitecture();
        var (osName, osVersion, build) = DetectOperatingSystem();
        var installMode = DetectInstallMode(baseDirectory ?? AppContext.BaseDirectory);

        return new SystemProfile(osName, osVersion, build, arch, installMode);
    }

    public static CpuArch DetectArchitecture()
    {
        var raw = RuntimeInformation.OSArchitecture;
        var mapped = raw switch
        {
            Architecture.X64 => CpuArch.X64,
            Architecture.Arm64 => CpuArch.Arm64,
            Architecture.X86 => CpuArch.X86,
            _ => CpuArch.Unknown
        };

        // Fallback to Windows env vars if process architecture ever reports unknown or Wow64
        if (OperatingSystem.IsWindows())
        {
            var archEnv = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432")
                          ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE");

            if (!string.IsNullOrWhiteSpace(archEnv))
            {
                if (archEnv.Equals("ARM64", StringComparison.OrdinalIgnoreCase)) return CpuArch.Arm64;
                if (archEnv.Equals("AMD64", StringComparison.OrdinalIgnoreCase) && mapped != CpuArch.Arm64) return CpuArch.X64;
                if (archEnv.Equals("x86", StringComparison.OrdinalIgnoreCase) && mapped == CpuArch.Unknown) return CpuArch.X86;
            }
        }

        return mapped;
    }

    public static InstallMode DetectInstallMode(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory)) return InstallMode.Portable;

        try
        {
            var marker = Path.Combine(baseDirectory, AppConstants.InstallMarkerFileName);
            var uninstaller = Path.Combine(baseDirectory, AppConstants.InnoUninstallerFileName);
            if (File.Exists(marker) || File.Exists(uninstaller))
            {
                return InstallMode.Installed;
            }
        }
        catch
        {
            // Default safely to portable if directory inspection fails
        }

        return InstallMode.Portable;
    }

    private static (string Name, string Version, int Build) DetectOperatingSystem()
    {
        var version = Environment.OSVersion.Version;
        var build = version.Build;

        if (OperatingSystem.IsWindows())
        {
            var name = version.Major switch
            {
                >= 10 when build >= 22000 => "Windows 11",
                >= 10 => "Windows 10",
                6 when version.Minor == 3 => "Windows 8.1",
                6 when version.Minor == 2 => "Windows 8",
                6 when version.Minor == 1 => "Windows 7",
                _ => "Windows"
            };
            return (name, $"{version.Major}.{version.Minor}.{build}", build);
        }

        if (OperatingSystem.IsLinux())
        {
            return ("Linux", version.ToString(), build);
        }

        if (OperatingSystem.IsMacOS())
        {
            return ("macOS", version.ToString(), build);
        }

        return (RuntimeInformation.OSDescription, version.ToString(), build);
    }
}
