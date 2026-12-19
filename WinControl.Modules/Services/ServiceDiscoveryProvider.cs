using System.Diagnostics;
using System.ServiceProcess;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Infrastructure.WindowsAPI;

namespace WinControl.Modules.Services;

/// <summary>
/// Inventories every service and driver service registered with the Service Control Manager.
/// Configuration comes from the registry (authoritative, includes drivers such as Ndu);
/// runtime state comes from the SCM; process ids from Win32_Service.
/// Strictly read-only.
/// </summary>
public sealed class ServiceDiscoveryProvider(ILogger<ServiceDiscoveryProvider> logger) : IDiscoveryProvider
{
    public const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";

    /// <summary>
    /// Conservative protection list. Being on this list never makes something "safe";
    /// it only adds protection on top of the evidence-based signals below.
    /// </summary>
    private static readonly HashSet<string> CoreServices = new(StringComparer.OrdinalIgnoreCase)
    {
        // Security
        "WinDefend", "WdNisSvc", "WdNisDrv", "WdFilter", "WdBoot", "Sense", "SecurityHealthService", "wscsvc",
        "mpssvc", "BFE", "SamSs", "KeyIso", "VaultSvc", "CryptSvc", "EFS", "SgrmBroker", "WinHttpAutoProxySvc",
        // Core platform
        "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "BrokerInfrastructure", "SystemEventsBroker", "Power",
        "PlugPlay", "EventLog", "ProfSvc", "gpsvc", "CoreMessagingRegistrar", "StateRepository", "Schedule",
        "Winmgmt", "UserManager", "TimeBrokerSvc", "AudioEndpointBuilder",
        // Boot, storage and recovery
        "VSS", "swprv", "volsnap", "volmgr", "volmgrx", "partmgr", "disk", "Ntfs", "ReFS", "fvevol", "BDESVC",
        "storahci", "stornvme", "iaStorAVC", "mountmgr", "TrustedInstaller", "wuauserv", "WaaSMedicSvc",
    };

    public Task<ModuleDiscoveryResult> DiscoverAsync(DiscoveryContext context, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        var sw = Stopwatch.StartNew();
        var warnings = new List<string>();

        context.Progress?.Report("Reading service configuration from registry…");
        var records = ReadRegistry(warnings, cancellationToken);

        context.Progress?.Report("Querying Service Control Manager…");
        var runtime = ReadRuntimeStatus(warnings);

        context.Progress?.Report("Querying process ids…");
        var pids = ReadProcessIds(warnings, cancellationToken);

        context.Progress?.Report("Resolving names and dependencies…");
        var names = new HashSet<string>(records.Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in records)
            foreach (var dep in r.DependOnService)
                (dependents.TryGetValue(dep, out var list) ? list : dependents[dep] = []).Add(r.Name);

        var strings = new Dictionary<string, string?>(StringComparer.Ordinal);
        string? Resolve(string? raw)
        {
            if (raw is null) return null;
            if (!strings.TryGetValue(raw, out var value))
                strings[raw] = value = IndirectString.Resolve(raw);
            return value;
        }

        var components = new List<ComponentInfo>(records.Count);
        foreach (var r in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            runtime.TryGetValue(r.Name, out var status);
            pids.TryGetValue(r.Name, out var pid);
            dependents.TryGetValue(r.Name, out var requiredBy);
            components.Add(BuildComponent(r, status, pid, requiredBy ?? [], names, Resolve));
        }

        logger.LogDebug("Services discovery: {Count} entries in {Ms} ms", components.Count, sw.ElapsedMilliseconds);
        return Task.FromResult(new ModuleDiscoveryResult
        {
            ModuleId = ServicesModule.ModuleId,
            Components = components,
            Warnings = warnings,
            StartedAt = started,
            Duration = sw.Elapsed,
        });
    }

    internal static List<ServiceRecord> ReadRegistry(List<string> warnings, CancellationToken ct)
    {
        var list = new List<ServiceRecord>();
        using var hklm = RegistryReader.OpenLocalMachine();
        using var root = hklm.OpenSubKey(ServicesKey, writable: false)
                         ?? throw new InvalidOperationException($@"HKLM\{ServicesKey} is not readable");
        var denied = 0;

        foreach (var name in root.GetSubKeyNames())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var key = root.OpenSubKey(name, writable: false);
                // Keys without a Type value are not services (e.g. leftover parameter keys, event log sources).
                if (key?.GetValue("Type") is not int type)
                    continue;

                string? S(string v) => key.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                int? I(string v) => key.GetValue(v) is int i ? i : null;
                string[] M(string v) => key.GetValue(v) switch
                {
                    string[] a => a.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray(),
                    string s when s.Length > 0 => [s],
                    _ => [],
                };

                bool hasTriggers;
                using (var t = key.OpenSubKey("TriggerInfo"))
                    hasTriggers = t is not null && t.SubKeyCount > 0;

                list.Add(new ServiceRecord
                {
                    Name = name,
                    Type = type,
                    Start = I("Start"),
                    ErrorControl = I("ErrorControl"),
                    ImagePath = S("ImagePath"),
                    RawDisplayName = S("DisplayName"),
                    RawDescription = S("Description"),
                    ObjectName = S("ObjectName"),
                    Group = S("Group"),
                    DependOnService = M("DependOnService"),
                    DependOnGroup = M("DependOnGroup"),
                    DelayedAutoStart = I("DelayedAutostart") == 1,
                    LaunchProtected = I("LaunchProtected"),
                    ServiceSidType = I("ServiceSidType"),
                    RequiredPrivileges = M("RequiredPrivileges"),
                    HasTriggers = hasTriggers,
                    Tag = I("Tag"),
                });
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
            {
                denied++;
            }
        }

        if (denied > 0)
            warnings.Add($"{denied} service registry key(s) could not be read (access denied). Run elevated to include them.");
        return list;
    }

    private Dictionary<string, ServiceControllerStatus> ReadRuntimeStatus(List<string> warnings)
    {
        var map = new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
        void Add(Func<ServiceController[]> source, string label)
        {
            try
            {
                foreach (var sc in source())
                {
                    using (sc)
                    {
                        try { map[sc.ServiceName] = sc.Status; }
                        catch (InvalidOperationException) { /* service vanished or status unreadable */ }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "SCM enumeration of {Label} failed", label);
                warnings.Add($"Could not enumerate {label} runtime status: {ex.Message}");
            }
        }

        Add(ServiceController.GetServices, "services");
        Add(ServiceController.GetDevices, "driver services");
        return map;
    }

    private Dictionary<string, int> ReadProcessIds(List<string> warnings, CancellationToken ct)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var row in WmiClient.Query("SELECT Name, ProcessId FROM Win32_Service WHERE ProcessId <> 0", cancellationToken: ct))
                if (row.GetString("Name") is { } n && row.GetInt64("ProcessId") is { } pid)
                    map[n] = (int)pid;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Win32_Service query failed");
            warnings.Add($"Process ids unavailable (WMI): {ex.Message}");
        }
        return map;
    }

    internal static ComponentInfo BuildComponent(
        ServiceRecord r,
        ServiceControllerStatus? status,
        int pid,
        IReadOnlyList<string> requiredBy,
        IReadOnlySet<string> existing,
        Func<string?, string?> resolve)
    {
        var isTemplate = ServiceConstants.IsUserServiceTemplate(r.Type);

        var state = ComponentState.Discovered | ComponentState.Installed;
        state |= r.Start == 4 ? ComponentState.Disabled : ComponentState.Enabled;
        state |= status switch
        {
            ServiceControllerStatus.Running => ComponentState.Running,
            ServiceControllerStatus.Stopped => ComponentState.Stopped,
            // The SCM enumerates every registered service and driver in any state, so absence means the
            // registry entry is not (yet) in the SCM database, e.g. created without the SCM API and pending a reboot.
            null => ComponentState.StateUnknown,
            _ => ComponentState.Paused,
        };

        var startText = ServiceConstants.StartType(r.Start, r.DelayedAutoStart, r.HasTriggers);
        var runText = isTemplate ? "Template (instantiated per user)"
            : status?.ToString() ?? "Not in SCM database";

        // Evidence-based protection.
        var reasons = new List<string>();
        if (r.LaunchProtected is > 0)
            reasons.Add($"runs as a protected service ({ServiceConstants.LaunchProtectedName(r.LaunchProtected)})");
        if (r.ErrorControl is 2 or 3)
            reasons.Add($"ErrorControl is {ServiceConstants.ErrorControlName(r.ErrorControl)}: Windows treats its failure as a boot failure");
        if (r.Start is 0 or 1)
            reasons.Add($"{ServiceConstants.StartType(r.Start, false, false)}-start driver loaded during boot");
        if (CoreServices.Contains(r.Name))
            reasons.Add("core Windows, security, storage or recovery component");

        var isProtected = reasons.Count > 0;
        var (risk, riskReason) = isProtected
            ? (RiskLevel.Critical, "Protected: " + string.Join("; ", reasons))
            : requiredBy.Count >= 3 ? (RiskLevel.High, $"Required by {requiredBy.Count} other services")
            : requiredBy.Count > 0 ? (RiskLevel.Medium, $"Required by {requiredBy.Count} other service(s)")
            : (RiskLevel.NotAssessed, "No dependents found. This does not mean it is safe to disable.");

        var deps = new List<ComponentDependency>();
        deps.AddRange(r.DependOnService.Select(d => new ComponentDependency(ServicesModule.ModuleId, d, d, DependencyDirection.DependsOn, existing.Contains(d))));
        deps.AddRange(requiredBy.Order(StringComparer.OrdinalIgnoreCase).Select(d => new ComponentDependency(ServicesModule.ModuleId, d, d, DependencyDirection.RequiredBy)));

        const string cfg = "Configuration", run = "Runtime", src = "Source";
        var props = new List<ComponentProperty>
        {
            new(cfg, "Service name", r.Name),
            new(cfg, "Type", ServiceConstants.TypeFlags(r.Type)),
            new(cfg, "Start type", startText),
            new(cfg, "Start (raw)", r.Start?.ToString()),
            new(cfg, "Error control", ServiceConstants.ErrorControlName(r.ErrorControl)),
            new(cfg, "Image path", r.ImagePath),
            new(cfg, "Account", r.ObjectName),
            new(cfg, "Load order group", r.Group),
            new(cfg, "Depends on groups", r.DependOnGroup.Length > 0 ? string.Join(", ", r.DependOnGroup) : null),
            new(cfg, "Trigger start", r.HasTriggers ? "Yes" : "No"),
            new(cfg, "Protection level", ServiceConstants.LaunchProtectedName(r.LaunchProtected)),
            new(cfg, "Service SID type", ServiceConstants.SidTypeName(r.ServiceSidType)),
            new(cfg, "Required privileges", r.RequiredPrivileges.Length > 0 ? string.Join(", ", r.RequiredPrivileges) : null),
            new(cfg, "Tag", r.Tag?.ToString()),
            new(run, "Status", runText),
            new(run, "Process id", pid > 0 ? pid.ToString() : null),
            new(src, "Registry key", $@"HKLM\{ServicesKey}\{r.Name}"),
        };

        var displayName = resolve(r.RawDisplayName);
        var description = resolve(r.RawDescription);
        if (displayName is null && r.RawDisplayName is not null)
            props.Add(new(src, "Display name (unresolvable resource)", r.RawDisplayName));
        if (description is null && r.RawDescription is not null)
            props.Add(new(src, "Description (unresolvable resource)", r.RawDescription));

        return new ComponentInfo
        {
            ModuleId = ServicesModule.ModuleId,
            Key = r.Name,
            Name = r.Name,
            DisplayName = displayName,
            Description = description,
            Category = ServiceConstants.Category(r.Type),
            State = state,
            StatusText = $"{runText} · {startText}",
            Risk = risk,
            RiskReason = riskReason,
            IsProtected = isProtected,
            ProtectionReason = isProtected ? string.Join("; ", reasons) : null,
            Properties = props.Where(p => !string.IsNullOrEmpty(p.Value)).ToList(),
            Dependencies = deps,
        };
    }
}
