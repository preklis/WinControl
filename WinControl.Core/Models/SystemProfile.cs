namespace WinControl.Core.Models;

/// <summary>Detected facts about the machine WinControl is running on.</summary>
public sealed record SystemProfile
{
    public string ComputerName { get; init; } = string.Empty;

    /// <summary>"Windows 10" or "Windows 11", derived from the build number (the registry ProductName is unreliable on 11).</summary>
    public string OsFamily { get; init; } = string.Empty;

    /// <summary>Caption as reported by Win32_OperatingSystem.</summary>
    public string OsCaption { get; init; } = string.Empty;

    public string EditionId { get; init; } = string.Empty;
    public string DisplayVersion { get; init; } = string.Empty;
    public int Build { get; init; }
    public int Ubr { get; init; }
    public string Architecture { get; init; } = string.Empty;
    public bool IsWindows11 => Build >= 22000;
    public bool IsServer { get; init; }
    public DateTimeOffset? InstallDate { get; init; }
    public DateTimeOffset? LastBoot { get; init; }

    public string Manufacturer { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string Processor { get; init; } = string.Empty;
    public int PhysicalCores { get; init; }
    public int LogicalProcessors { get; init; }
    public ulong TotalMemoryBytes { get; init; }
    public IReadOnlyList<string> Gpus { get; init; } = [];
    public string BiosVersion { get; init; } = string.Empty;
    public string FirmwareType { get; init; } = string.Empty;
    public bool? SecureBootEnabled { get; init; }
    public bool? IsVirtualMachine { get; init; }

    public bool IsElevated { get; init; }
    public string UserName { get; init; } = string.Empty;

    /// <summary>Problems encountered while detecting; individual fields may be empty.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public string BuildString => Ubr > 0 ? $"{Build}.{Ubr}" : Build.ToString();
}
