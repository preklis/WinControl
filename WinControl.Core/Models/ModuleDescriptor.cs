namespace WinControl.Core.Models;

public enum ImplementationStatus
{
    /// <summary>Works and is tested.</summary>
    Implemented,

    /// <summary>Planned, not yet available. The UI shows it disabled.</summary>
    Planned,

    /// <summary>Windows does not support it, or WinControl deliberately refuses it.</summary>
    NotSupported,
}

/// <summary>Describes one operation a module can perform, and how complete it is.</summary>
public sealed record OperationDescriptor(
    string Id,
    string Name,
    string Description,
    ImplementationStatus Status,
    bool RequiresElevation,
    bool MayRequireRestart,
    bool Reversible,
    string Compatibility,
    string? Notes = null)
{
    public bool IsReadOnly { get; init; }
}

/// <summary>Static metadata about a management module.</summary>
public sealed record ModuleDescriptor(
    string Id,
    string Name,
    string Group,
    string Description,
    string Icon,
    IReadOnlyList<string> DataSources,
    IReadOnlyList<OperationDescriptor> Operations,
    string Compatibility);
