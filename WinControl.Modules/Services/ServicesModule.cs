using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.Modules.Services;

/// <summary>Windows Services Manager: Win32 services, per-user services and driver services (e.g. Ndu).</summary>
public sealed class ServicesModule(ServiceDiscoveryProvider discovery) : IManagementModule
{
    public const string ModuleId = "services";

    private const string Compat = "Windows 10 (1507+) and Windows 11";

    public ModuleDescriptor Descriptor { get; } = new(
        ModuleId,
        "Services & Driver Services",
        "System",
        "Every service registered with the Service Control Manager, including kernel and file system driver services (such as Ndu), per-user service templates and instances.",
        "\uE912",
        [
            @"Registry: HKLM\SYSTEM\CurrentControlSet\Services (configuration)",
            "Service Control Manager (runtime status)",
            "WMI Win32_Service (process ids)",
        ],
        [
            new("inventory", "Inventory", "List all services and driver services with configuration, status and dependencies.",
                ImplementationStatus.Implemented, RequiresElevation: false, MayRequireRestart: false, Reversible: true, Compat) { IsReadOnly = true },
            new("start", "Start", "Start a stopped service.",
                ImplementationStatus.Planned, RequiresElevation: true, MayRequireRestart: false, Reversible: true, Compat),
            new("stop", "Stop", "Stop a running service. Dependent services are stopped first and listed in the preview.",
                ImplementationStatus.Planned, RequiresElevation: true, MayRequireRestart: false, Reversible: true, Compat),
            new("restart", "Restart", "Stop and start a service.",
                ImplementationStatus.Planned, RequiresElevation: true, MayRequireRestart: false, Reversible: true, Compat),
            new("set-start-type", "Change start type", "Set Automatic, Automatic (Delayed), Manual or Disabled. The original value is backed up first.",
                ImplementationStatus.Planned, RequiresElevation: true, MayRequireRestart: true, Reversible: true, Compat,
                "Driver services (Boot/System start) and protected services are refused."),
            new("restore", "Restore from backup", "Restore the original start type from a backup.",
                ImplementationStatus.Planned, RequiresElevation: true, MayRequireRestart: true, Reversible: true, Compat),
            new("delete", "Delete service", "Removing service registrations is destructive and undocumented for system services.",
                ImplementationStatus.NotSupported, RequiresElevation: true, MayRequireRestart: true, Reversible: false, Compat,
                "Deliberately not offered."),
        ],
        Compat);

    public IDiscoveryProvider Discovery => discovery;

    /// <summary>Read-only until the start/stop/start-type operations are implemented and tested.</summary>
    public IManagementProvider? Management => null;
}
