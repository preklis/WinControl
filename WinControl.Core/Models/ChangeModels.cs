namespace WinControl.Core.Models;

/// <summary>A request to perform an operation on a component.</summary>
public sealed record OperationRequest(
    string OperationId,
    IReadOnlyDictionary<string, string>? Arguments = null);

/// <summary>One concrete modification that an operation would perform.</summary>
public sealed record PlannedChange(string Target, string Setting, string? CurrentValue, string? NewValue);

/// <summary>
/// The result of planning an operation, shown to the user before anything is applied.
/// Nothing touches the system until the user confirms a preview.
/// </summary>
public sealed class ChangePreview
{
    public required ComponentInfo Component { get; init; }
    public required OperationRequest Request { get; init; }
    public required OperationDescriptor Operation { get; init; }
    public IReadOnlyList<PlannedChange> Changes { get; init; } = [];
    public IReadOnlyList<string> Consequences { get; init; } = [];
    public IReadOnlyList<string> AffectedDependents { get; init; } = [];
    public bool RequiresElevation { get; init; }
    public bool RequiresRestart { get; init; }
    public bool RequiresConfirmation { get; init; }

    /// <summary>If set, the operation is refused and must not be applied.</summary>
    public string? BlockedReason { get; init; }

    public bool IsBlocked => BlockedReason is not null;
}

public enum OperationOutcome
{
    Succeeded,
    Failed,
    Blocked,
    Cancelled,
    RolledBack,
}

public sealed record OperationResult(
    OperationOutcome Outcome,
    string Message,
    long? BackupId = null,
    bool RestartRequired = false);

/// <summary>An entry in the permanent change history.</summary>
public sealed record ChangeRecord
{
    public long Id { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public required string ModuleId { get; init; }
    public required string ComponentKey { get; init; }
    public required string OperationId { get; init; }
    public string? BeforeJson { get; init; }
    public string? AfterJson { get; init; }
    public OperationOutcome Outcome { get; init; }
    public string Message { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public bool Elevated { get; init; }
    public long? BackupId { get; init; }
}

/// <summary>A saved copy of a component's original configuration.</summary>
public sealed record BackupRecord
{
    public long Id { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public required string ModuleId { get; init; }
    public required string ComponentKey { get; init; }
    public required string Description { get; init; }

    /// <summary>Module-specific serialized configuration, sufficient to restore.</summary>
    public required string PayloadJson { get; init; }

    public bool Restored { get; init; }
}
