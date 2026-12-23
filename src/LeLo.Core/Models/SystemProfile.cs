namespace LeLo.Core.Models;

public enum CpuArch
{
    Unknown,
    X86,
    X64,
    Arm64
}

public enum InstallMode
{
    Portable,
    Installed
}

public sealed record SystemProfile(
    string OsName,
    string OsVersion,
    int BuildNumber,
    CpuArch Architecture,
    InstallMode InstallMode)
{
    public string ArchitectureLabel => Architecture switch
    {
        CpuArch.X64 => "x64",
        CpuArch.Arm64 => "ARM64",
        CpuArch.X86 => "x86",
        _ => "Unknown"
    };

    public string InstallModeLabel => InstallMode == InstallMode.Installed ? "Installed" : "Portable";

    public string DisplayLabel => $"{OsName} • {ArchitectureLabel}";
}
