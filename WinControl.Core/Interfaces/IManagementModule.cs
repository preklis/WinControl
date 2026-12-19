using WinControl.Core.Models;

namespace WinControl.Core.Interfaces;

/// <summary>
/// Common contract for every management module (Services, Drivers, Features, ...).
/// A module is a descriptor plus a discovery provider, and optionally a management provider.
/// A module with no management provider is read-only.
/// </summary>
public interface IManagementModule
{
    ModuleDescriptor Descriptor { get; }

    IDiscoveryProvider Discovery { get; }

    /// <summary>Null when the module only supports read-only discovery.</summary>
    IManagementProvider? Management { get; }
}

/// <summary>Context passed to discovery providers.</summary>
public sealed record DiscoveryContext(SystemProfile System, IProgress<string>? Progress = null);

/// <summary>Read-only inventory of real system state. Must never modify the system.</summary>
public interface IDiscoveryProvider
{
    Task<ModuleDiscoveryResult> DiscoverAsync(DiscoveryContext context, CancellationToken cancellationToken);
}

/// <summary>Plans and applies modifications. Apply must only accept a preview produced by Preview.</summary>
public interface IManagementProvider
{
    Task<ChangePreview> PreviewAsync(ComponentInfo component, OperationRequest request, CancellationToken cancellationToken);

    /// <summary>Back up, apply, verify, and record the change. Must refuse blocked previews.</summary>
    Task<OperationResult> ApplyAsync(ChangePreview preview, CancellationToken cancellationToken);

    /// <summary>Restore a component from a backup created by this provider.</summary>
    Task<OperationResult> RestoreAsync(BackupRecord backup, CancellationToken cancellationToken);
}
