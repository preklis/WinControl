namespace WinControl.Core.Models;

/// <summary>A single discovered, configurable Windows component (service, driver, feature, task...).</summary>
public sealed class ComponentInfo
{
    /// <summary>Id of the module that discovered this component.</summary>
    public required string ModuleId { get; init; }

    /// <summary>Stable identifier, unique within the module (e.g. the service name).</summary>
    public required string Key { get; init; }

    /// <summary>Globally unique id: "{ModuleId}:{Key}".</summary>
    public string Id => $"{ModuleId}:{Key}";

    /// <summary>Short technical name.</summary>
    public required string Name { get; init; }

    /// <summary>Human readable name as reported by Windows, if any.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Description as reported by Windows. Never synthesized.</summary>
    public string? Description { get; init; }

    /// <summary>Category within the module (used by category filters).</summary>
    public string Category { get; init; } = "General";

    public ComponentState State { get; init; } = ComponentState.Discovered;

    /// <summary>Short human readable status, e.g. "Running · Automatic (Delayed)".</summary>
    public string StatusText { get; init; } = string.Empty;

    public RiskLevel Risk { get; init; } = RiskLevel.NotAssessed;

    /// <summary>Why the risk level was assigned (evidence, not guesses).</summary>
    public string? RiskReason { get; init; }

    /// <summary>Protected components cannot be disabled/removed by WinControl.</summary>
    public bool IsProtected { get; init; }

    public string? ProtectionReason { get; init; }

    public IReadOnlyList<ComponentProperty> Properties { get; init; } = [];

    public IReadOnlyList<ComponentDependency> Dependencies { get; init; } = [];

    public DateTimeOffset DiscoveredAt { get; init; } = DateTimeOffset.UtcNow;

    public string Title => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName!;

    public string? GetProperty(string name) =>
        Properties.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.Value;
}

/// <summary>A raw configuration value read from the system.</summary>
public sealed record ComponentProperty(string Group, string Name, string? Value);

public enum DependencyDirection
{
    /// <summary>This component requires the target.</summary>
    DependsOn,

    /// <summary>The target requires this component.</summary>
    RequiredBy,
}

/// <summary>A dependency edge. TargetKey refers to a component within TargetModuleId.</summary>
public sealed record ComponentDependency(
    string TargetModuleId,
    string TargetKey,
    string TargetName,
    DependencyDirection Direction,
    bool TargetExists = true);
