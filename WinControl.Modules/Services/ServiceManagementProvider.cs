using System.Globalization;
using System.ServiceProcess;
using Microsoft.Extensions.Logging;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Core.Services;
using WinControl.Infrastructure.Backup;
using WinControl.Infrastructure.WindowsAPI;

namespace WinControl.Modules.Services;

/// <summary>Start, stop, restart and start-type changes through the Service Control Manager.</summary>
public sealed class ServiceManagementProvider(
    SafetyGuard guard,
    BackupService backups,
    IBackupStore backupStore,
    ILogger<ServiceManagementProvider> logger) : IManagementProvider
{
    public const string ModeArgument = "mode";
    private const string BackupIdArgument = "backupId";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Start types a user may choose. Boot/System are never offered.</summary>
    public static IReadOnlyList<ServiceStartMode2> SelectableModes { get; } =
        [ServiceStartMode2.Automatic, ServiceStartMode2.AutomaticDelayed, ServiceStartMode2.Manual, ServiceStartMode2.Disabled];

    public static string ModeName(ServiceStartMode2 m) => m switch
    {
        ServiceStartMode2.AutomaticDelayed => "Automatic (Delayed Start)",
        _ => m.ToString(),
    };

    public async Task<ChangePreview> PreviewAsync(ComponentInfo component, OperationRequest request, CancellationToken cancellationToken)
    {
        var op = ServicesModule.Operation(request.OperationId);
        var name = component.Key;
        var type = TypeOf(component);
        var isDriver = ServiceConstants.IsDriver(type);
        var current = ServiceConfigurator.GetStartMode(name);
        var status = ServiceConfigurator.GetStatus(name);
        var changes = new List<PlannedChange>();
        var consequences = new List<string>();
        var affected = new List<string>();
        var args = new Dictionary<string, string>(request.Arguments ?? new Dictionary<string, string>());
        string? blocked = null;
        var reduces = false;
        var restart = false;

        if (ServiceConstants.IsUserServiceTemplate(type))
            blocked = "Per-user service templates are managed by Windows; change the per-user instance instead.";
        else if (current is ServiceStartMode2.Boot or ServiceStartMode2.System)
            blocked = "Boot and System start drivers load during startup; WinControl does not change them.";

        switch (request.OperationId)
        {
            case "start":
                if (isDriver) blocked ??= "Drivers are not started or stopped at runtime. Change the start type and restart instead.";
                if (current == ServiceStartMode2.Disabled) blocked ??= "The service is disabled. Change its start type first.";
                if (status == ServiceControllerStatus.Running) blocked ??= "Already running.";
                changes.Add(new PlannedChange(name, "Status", status?.ToString(), "Running"));
                break;

            case "stop":
            case "restart":
                reduces = request.OperationId == "stop";
                if (isDriver) blocked ??= "Drivers are not started or stopped at runtime. Change the start type and restart instead.";
                if (status != ServiceControllerStatus.Running) blocked ??= "Not running.";
                affected.AddRange(ServiceConfigurator.RunningDependents(name));
                changes.Add(new PlannedChange(name, "Status", status?.ToString(), request.OperationId == "stop" ? "Stopped" : "Running (restarted)"));
                if (affected.Count > 0)
                    consequences.Add($"These running services depend on it and will be stopped first: {string.Join(", ", affected)}." +
                                     (request.OperationId == "restart" ? " They are started again afterwards." : ""));
                consequences.Add("This lasts until the next restart; the start type is not changed.");
                break;

            case "set-start-type":
                if (!args.TryGetValue(ModeArgument, out var m) || !Enum.TryParse<ServiceStartMode2>(m, out var target) || !SelectableModes.Contains(target))
                {
                    blocked ??= "Choose Automatic, Automatic (Delayed Start), Manual or Disabled.";
                    break;
                }
                if (isDriver && target == ServiceStartMode2.AutomaticDelayed) blocked ??= "Drivers cannot use delayed start.";
                if (current == target) blocked ??= $"Already {ModeName(target)}.";
                reduces = target is ServiceStartMode2.Disabled or ServiceStartMode2.Manual;
                restart = isDriver;
                changes.Add(new PlannedChange(name, "Start type", current is null ? null : ModeName(current.Value), ModeName(target)));
                var dependents = component.Dependencies.Where(d => d.Direction == DependencyDirection.RequiredBy).Select(d => d.TargetName).ToList();
                if (target == ServiceStartMode2.Disabled && dependents.Count > 0)
                    consequences.Add($"{dependents.Count} service(s) depend on it and will fail to start: {string.Join(", ", dependents.Take(12))}{(dependents.Count > 12 ? ", …" : "")}.");
                consequences.Add(isDriver
                    ? "Drivers pick up a new start type after a restart."
                    : "The running state does not change now; the new start type applies from the next start.");
                consequences.Add("The current start type is backed up first, so you can restore it.");
                break;

            case "restore":
                var backup = (await backupStore.GetAllAsync(cancellationToken).ConfigureAwait(false))
                    .Where(b => b.ModuleId == ServicesModule.ModuleId && b.ComponentKey.Equals(name, StringComparison.OrdinalIgnoreCase) && !b.Restored)
                    .MaxBy(b => b.Id);
                if (backup is null) { blocked ??= "There is no saved start type for this service."; break; }
                args[BackupIdArgument] = backup.Id.ToString(CultureInfo.InvariantCulture);
                var saved = BackupService.ReadPayload<ServiceBackup>(backup);
                changes.Add(new PlannedChange(name, "Start type", current is null ? null : ModeName(current.Value), saved is null ? "?" : ModeName(saved.Mode)));
                restart = isDriver;
                break;

            default:
                blocked = $"Unknown operation '{request.OperationId}'.";
                break;
        }

        blocked ??= guard.Check(component, op, reduces);

        return new ChangePreview
        {
            Component = component,
            Request = request with { Arguments = args },
            Operation = op,
            Changes = changes,
            Consequences = consequences,
            AffectedDependents = affected,
            RequiresElevation = op.RequiresElevation,
            RequiresRestart = restart,
            RequiresConfirmation = true,
            BlockedReason = blocked,
        };
    }

    public async Task<OperationResult> ApplyAsync(ChangePreview preview, CancellationToken cancellationToken)
    {
        if (preview.IsBlocked)
        {
            var refused = new OperationResult(OperationOutcome.Blocked, preview.BlockedReason!);
            await backups.RecordAsync(preview, refused, null, null, cancellationToken).ConfigureAwait(false);
            return refused;
        }

        var name = preview.Component.Key;
        var beforeMode = ServiceConfigurator.GetStartMode(name);
        var beforeStatus = ServiceConfigurator.GetStatus(name);
        OperationResult result;
        try
        {
            result = await Task.Run(() => Execute(preview, name, beforeMode), cancellationToken).ConfigureAwait(false);
            if (preview.Request.OperationId == "set-start-type" && result.Outcome == OperationOutcome.Succeeded)
            {
                var backupId = await backups.BackupAsync(ServicesModule.ModuleId, name,
                    $"{name}: start type {ModeName(beforeMode!.Value)}", new ServiceBackup(beforeMode.Value), cancellationToken).ConfigureAwait(false);
                result = result with { BackupId = backupId };
            }
            if (preview.Request.OperationId == "restore" && result.Outcome == OperationOutcome.Succeeded)
                await backupStore.MarkRestoredAsync(long.Parse(preview.Request.Arguments![BackupIdArgument], CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Service operation {Op} on {Service} failed", preview.Request.OperationId, name);
            result = new OperationResult(OperationOutcome.Failed, $"{name}: {ex.Message}");
        }

        var after = new { Start = ServiceConfigurator.GetStartMode(name)?.ToString(), Status = ServiceConfigurator.GetStatus(name)?.ToString() };
        await backups.RecordAsync(preview, result, new { Start = beforeMode?.ToString(), Status = beforeStatus?.ToString() }, after, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private OperationResult Execute(ChangePreview preview, string name, ServiceStartMode2? beforeMode)
    {
        switch (preview.Request.OperationId)
        {
            case "start":
                ServiceConfigurator.Start(name, Timeout);
                return new(OperationOutcome.Succeeded, $"{name} started.");

            case "stop":
                foreach (var d in preview.AffectedDependents) ServiceConfigurator.Stop(d, Timeout);
                ServiceConfigurator.Stop(name, Timeout);
                return new(OperationOutcome.Succeeded, preview.AffectedDependents.Count > 0
                    ? $"{name} stopped, along with {string.Join(", ", preview.AffectedDependents)}."
                    : $"{name} stopped.");

            case "restart":
                foreach (var d in preview.AffectedDependents) ServiceConfigurator.Stop(d, Timeout);
                ServiceConfigurator.Stop(name, Timeout);
                ServiceConfigurator.Start(name, Timeout);
                foreach (var d in preview.AffectedDependents)
                {
                    try { ServiceConfigurator.Start(d, Timeout); }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
                    { logger.LogWarning(ex, "Dependent {Dep} did not restart", d); }
                }
                return new(OperationOutcome.Succeeded, $"{name} restarted.");

            case "set-start-type":
                var target = Enum.Parse<ServiceStartMode2>(preview.Request.Arguments![ModeArgument]);
                ServiceConfigurator.SetStartMode(name, target);
                var now = ServiceConfigurator.GetStartMode(name);
                if (now != target)
                {
                    if (beforeMode is { } b) ServiceConfigurator.SetStartMode(name, b);
                    return new(OperationOutcome.RolledBack, $"{name}: Windows did not apply {ModeName(target)}; the original start type was put back.");
                }
                return new(OperationOutcome.Succeeded, $"{name}: start type {ModeName(beforeMode!.Value)} → {ModeName(target)}.",
                    RestartRequired: preview.RequiresRestart);

            case "restore":
                var id = long.Parse(preview.Request.Arguments![BackupIdArgument], CultureInfo.InvariantCulture);
                var backup = backupStore.GetAsync(id).GetAwaiter().GetResult() ?? throw new InvalidOperationException($"Backup {id} no longer exists.");
                var saved = BackupService.ReadPayload<ServiceBackup>(backup) ?? throw new InvalidOperationException("The backup is unreadable.");
                ServiceConfigurator.SetStartMode(name, saved.Mode);
                return new(OperationOutcome.Succeeded, $"{name}: start type restored to {ModeName(saved.Mode)}.", id, preview.RequiresRestart);

            default:
                return new(OperationOutcome.Blocked, $"Unknown operation '{preview.Request.OperationId}'.");
        }
    }

    /// <summary>Restores the exact backup chosen on the Backups page (not necessarily the latest).</summary>
    public Task<OperationResult> RestoreAsync(BackupRecord backup, CancellationToken cancellationToken)
    {
        var component = new ComponentInfo { ModuleId = ServicesModule.ModuleId, Key = backup.ComponentKey, Name = backup.ComponentKey };
        var op = ServicesModule.Operation("restore");
        var preview = new ChangePreview
        {
            Component = component,
            Request = new OperationRequest("restore", new Dictionary<string, string> { [BackupIdArgument] = backup.Id.ToString(CultureInfo.InvariantCulture) }),
            Operation = op,
            RequiresElevation = true,
            RequiresRestart = ServiceConstants.IsDriver(TypeFromRegistry(backup.ComponentKey)),
            BlockedReason = guard.Check(component, op, reducesFunctionality: false),
        };
        return ApplyAsync(preview, cancellationToken);
    }

    private static int TypeFromRegistry(string name) => RegistryReader.GetInt($@"{ServiceDiscoveryProvider.ServicesKey}\{name}", "Type") ?? 0x10;

    /// <summary>Reads the numeric SERVICE_* type from the component (falls back to the registry).</summary>
    internal static int TypeOf(ComponentInfo c)
    {
        var raw = c.GetProperty("Type");
        var i = raw?.LastIndexOf("(0x", StringComparison.Ordinal) ?? -1;
        if (i >= 0 && int.TryParse(raw![(i + 3)..].TrimEnd(')'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var t))
            return t;
        return TypeFromRegistry(c.Key);
    }
}

/// <summary>Backup payload for a service: its start type before the change.</summary>
public sealed record ServiceBackup(ServiceStartMode2 Mode);
