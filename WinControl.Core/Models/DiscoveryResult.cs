namespace WinControl.Core.Models;

/// <summary>Result of one discovery run of one module.</summary>
public sealed class ModuleDiscoveryResult
{
    public required string ModuleId { get; init; }
    public required IReadOnlyList<ComponentInfo> Components { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public DateTimeOffset StartedAt { get; init; }
    public TimeSpan Duration { get; init; }
    public bool Success { get; init; } = true;
    public string? Error { get; init; }

    public static ModuleDiscoveryResult Failed(string moduleId, DateTimeOffset startedAt, TimeSpan duration, string error) => new()
    {
        ModuleId = moduleId,
        Components = [],
        StartedAt = startedAt,
        Duration = duration,
        Success = false,
        Error = error,
    };
}

public enum ScanStatus
{
    NotScanned,
    Scanning,
    Completed,
    CompletedWithWarnings,
    Failed,
    Cancelled,
}

/// <summary>Live status of a module in the discovery engine.</summary>
public sealed record ModuleScanState(
    string ModuleId,
    ScanStatus Status,
    int ComponentCount,
    DateTimeOffset? LastScan,
    TimeSpan? LastDuration,
    string? Message);
