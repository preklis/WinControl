using System.Reflection;
using WinControl.Core.Interfaces;

namespace WinControl.Modules;

/// <summary>
/// Plugin-style module registration: every non-abstract IManagementModule in this assembly is registered,
/// together with its provider types, so adding a module requires no edits elsewhere.
/// </summary>
public static class ModuleCatalog
{
    public static IReadOnlyList<Type> ModuleTypes { get; } = Find(typeof(IManagementModule));

    /// <summary>Discovery and management provider implementations, registered as themselves.</summary>
    public static IReadOnlyList<Type> ProviderTypes { get; } =
        Find(typeof(IDiscoveryProvider)).Concat(Find(typeof(IManagementProvider))).Distinct().ToList();

    /// <summary>Other shared module services (e.g. the gaming setting list).</summary>
    public static IReadOnlyList<Type> SupportTypes { get; } = [typeof(Gaming.GamingTweaks)];

    private static List<Type> Find(Type contract) =>
        typeof(ModuleCatalog).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && contract.IsAssignableFrom(t))
            .ToList();

    /// <summary>
    /// Modules from the project plan that do not exist yet. Shown in the UI as "not implemented"
    /// so nothing pretends to work. Remove an entry when its module ships.
    /// </summary>
    public static IReadOnlyList<PlannedModule> Planned { get; } =
    [
        new("Drivers", "Hardware", "Installed driver packages (driver store), signing, versions and devices using them."),
        new("Devices", "Hardware", "Plug and Play devices, problem codes, enable/disable."),
        new("Optional Features", "Features", "Windows optional features (DISM), enabled/disabled/available."),
        new("Capabilities", "Features", "Features on Demand / Windows capabilities."),
        new("Installed Applications", "Applications", "Win32 applications from uninstall registry keys."),
        new("AppX Packages", "Applications", "Store/AppX/MSIX packages, provisioned packages."),
        new("Scheduled Tasks", "System", "Task Scheduler tasks, triggers, actions, state."),
        new("Registry", "System", "Registry browser and curated, documented settings."),
        new("Startup", "Applications", "Run keys, startup folders, startup-approved state."),
        new("Network", "Network", "Adapters, IP configuration, profiles, bindings."),
        new("Firewall Rules", "Security", "Windows Defender Firewall profiles and rules."),
        new("Privacy", "Privacy", "Documented privacy and telemetry policies, app permissions."),
        new("Security", "Security", "Defender, SmartScreen, VBS/HVCI, BitLocker, UAC status."),
        new("Certificates", "Security", "Machine and user certificate stores."),
        new("Windows Update", "System", "Update history, policies, pending updates."),
        new("Power", "Hardware", "Power plans, settings, sleep states, hibernation."),
        new("CPU", "Hardware", "Processor information and power management."),
        new("GPU", "Hardware", "Graphics adapters, drivers, hardware scheduling."),
        new("Memory", "Hardware", "Physical memory, page file, memory compression."),
        new("Storage", "Hardware", "Disks, volumes, Storage Sense, TRIM."),
        new("Boot", "System", "BCD entries, boot configuration, fast startup."),
        new("Windows UI", "Personalization", "Explorer, taskbar and Start settings."),
        new("Processes", "System", "Running processes and resource usage."),
        new("System Policies", "System", "Applied Group Policy / MDM policy values."),
        new("Maintenance", "System", "Automatic maintenance, cleanup, component store."),
        new("Recovery", "System", "System Restore, WinRE, restore points."),
        new("Bluetooth & USB", "Hardware", "Bluetooth radios/devices, USB controllers and policies."),
        new("Audio & Multimedia", "Hardware", "Audio endpoints, codecs, media features."),
        new("Printing", "Hardware", "Printers, drivers, spooler configuration."),
        new("Virtualization", "Features", "Hyper-V, WSL, Sandbox, VBS status."),
        new("Accessibility", "Personalization", "Accessibility features and settings."),
        new("File System", "System", "NTFS behaviour, long paths, 8.3 names, filters."),
        new("Environment Variables", "System", "Machine and user environment variables."),
        new("Shell Extensions", "Applications", "Context menu handlers and shell extensions."),
        new("Developer Features", "Features", "Developer Mode, sudo, PowerShell policy."),
    ];
}

public sealed record PlannedModule(string Name, string Group, string Description);
