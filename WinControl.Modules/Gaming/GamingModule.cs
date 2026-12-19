using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Core.Services;
using WinControl.Infrastructure.Backup;

namespace WinControl.Modules.Gaming;

/// <summary>Gaming: documented, reversible settings that affect game performance, compared to a game profile.</summary>
public sealed class GamingModule(GamingDiscoveryProvider discovery, GamingManagementProvider management) : IManagementModule
{
    public const string ModuleId = "gaming";
    public const string ApplyOperation = "apply";
    public const string RevertOperation = "revert";
    private const string Compat = "Windows 10 and Windows 11 (see each setting)";

    public ModuleDescriptor Descriptor { get; } = new(
        ModuleId,
        "Gaming",
        "Performance",
        "Settings that affect game performance, compared to a game profile. Every change is previewed, backed up first and can be reverted.",
        "\uE7FC",
        ["Power plans (powrprof)", "Registry (Game Mode, Game Bar, GPU scheduling)", "SystemParametersInfo (mouse)", "Service Control Manager (Ndu)"],
        [
            new("inventory", "Inventory", "Read each setting's current value and compare it to the game profile.",
                ImplementationStatus.Implemented, RequiresElevation: false, MayRequireRestart: false, Reversible: true, Compat) { IsReadOnly = true },
            new(ApplyOperation, "Apply game profile value", "Back up the current value, change it to the game profile value, then verify it took effect.",
                ImplementationStatus.Implemented, RequiresElevation: false, MayRequireRestart: true, Reversible: true, Compat,
                "Admin rights and restart needs depend on the setting."),
            new(RevertOperation, "Revert", "Restore the value saved before the last change.",
                ImplementationStatus.Implemented, RequiresElevation: false, MayRequireRestart: true, Reversible: true, Compat),
        ],
        Compat);

    public IDiscoveryProvider Discovery => discovery;

    public IManagementProvider? Management => management;
}

public sealed class GamingDiscoveryProvider(GamingTweaks tweaks, ILogger<GamingDiscoveryProvider> logger) : IDiscoveryProvider
{
    public Task<ModuleDiscoveryResult> DiscoverAsync(DiscoveryContext context, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var started = DateTimeOffset.UtcNow;
        var warnings = new List<string>();
        var components = new List<ComponentInfo>();

        foreach (var tweak in tweaks.All)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TweakReading reading;
            try
            {
                reading = tweak.Read();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Reading {Tweak} failed", tweak.Id);
                warnings.Add($"{tweak.Name}: {ex.Message}");
                reading = new TweakReading("Could not read", false, false, ex.Message, new Dictionary<string, string?>());
            }
            components.Add(ToComponent(tweak, reading));
        }

        return Task.FromResult(new ModuleDiscoveryResult
        {
            ModuleId = GamingModule.ModuleId,
            Components = components,
            Warnings = warnings,
            StartedAt = started,
            Duration = sw.Elapsed,
        });
    }

    internal static ComponentInfo ToComponent(PerformanceTweak tweak, TweakReading reading)
    {
        var state = ComponentState.Discovered | (reading.Available ? ComponentState.Installed : ComponentState.StateUnknown);
        var props = new List<ComponentProperty>
        {
            new("Setting", "Current", reading.Current),
            new("Setting", "Game profile", tweak.Target),
            new("Setting", "Matches profile", reading.Available ? (reading.AtTarget ? "Yes" : "No") : "Not available"),
            new("Setting", "Unavailable because", reading.UnavailableReason),
            new("Change", "Effect", tweak.Effect),
            new("Change", "Trade-off", tweak.TradeOff),
            new("Change", "Needs administrator", tweak.RequiresElevation ? "Yes" : "No"),
            new("Change", "Needs restart", tweak.RequiresRestart ? "Yes" : "No"),
            new("Source", "Stored in", tweak.Source),
            new("Source", "Compatibility", tweak.Compatibility),
        };

        return new ComponentInfo
        {
            ModuleId = GamingModule.ModuleId,
            Key = tweak.Id,
            Name = tweak.Name,
            DisplayName = tweak.Name,
            Description = tweak.Description,
            Category = "Gaming",
            State = state,
            StatusText = reading.Available ? $"{reading.Current} → {tweak.Target}" : "Not available",
            Risk = tweak.ReducesFunctionality ? RiskLevel.Medium : RiskLevel.Low,
            RiskReason = tweak.TradeOff,
            Properties = props.Where(p => !string.IsNullOrEmpty(p.Value)).ToList(),
            Dependencies = tweak.Related is { } r
                ? [new ComponentDependency(r.ModuleId, r.Key, r.Key, DependencyDirection.DependsOn)]
                : [],
        };
    }
}

public sealed class GamingManagementProvider(
    GamingTweaks tweaks,
    SafetyGuard guard,
    BackupService backups,
    IBackupStore backupStore,
    ILogger<GamingManagementProvider> logger) : IManagementProvider
{
    public const string BackupIdArgument = "backupId";

    private static readonly OperationDescriptor ApplyOp = new(GamingModule.ApplyOperation, "Apply game profile value", "",
        ImplementationStatus.Implemented, false, true, true, "");
    private static readonly OperationDescriptor RevertOp = new(GamingModule.RevertOperation, "Revert", "",
        ImplementationStatus.Implemented, false, true, true, "");

    /// <summary>The most recent backup of a setting that has not been restored yet.</summary>
    public async Task<BackupRecord?> LatestBackupAsync(string tweakId, CancellationToken ct = default) =>
        (await backupStore.GetAllAsync(ct).ConfigureAwait(false))
            .Where(b => b.ModuleId == GamingModule.ModuleId && b.ComponentKey == tweakId && !b.Restored)
            .MaxBy(b => b.Id);

    public async Task<ChangePreview> PreviewAsync(ComponentInfo component, OperationRequest request, CancellationToken cancellationToken)
    {
        var tweak = tweaks.Find(component.Key) ?? throw new ArgumentException($"Unknown setting '{component.Key}'");
        var reading = tweak.Read();
        var isRevert = request.OperationId == GamingModule.RevertOperation;
        var op = (isRevert ? RevertOp : ApplyOp) with { RequiresElevation = tweak.RequiresElevation, MayRequireRestart = tweak.RequiresRestart };

        string? blocked = guard.Check(component, op, reducesFunctionality: !isRevert && tweak.ReducesFunctionality);
        var changes = new List<PlannedChange>();
        var consequences = new List<string>();
        var args = new Dictionary<string, string>();

        if (isRevert)
        {
            var backup = await LatestBackupAsync(tweak.Id, cancellationToken).ConfigureAwait(false);
            if (backup is null)
                blocked ??= "There is no saved value to revert to.";
            else
            {
                args[BackupIdArgument] = backup.Id.ToString(CultureInfo.InvariantCulture);
                var prefix = tweak.Name + ": ";
                var saved = backup.Description.StartsWith(prefix, StringComparison.Ordinal) ? backup.Description[prefix.Length..] : "the saved value";
                changes.Add(new PlannedChange(tweak.Name, tweak.Source, reading.Current, $"{saved} (saved {backup.CreatedAt.ToLocalTime():g})"));
            }
        }
        else
        {
            if (!reading.Available) blocked ??= reading.UnavailableReason ?? "Not available on this PC.";
            else if (reading.AtTarget) blocked ??= "Already matches the game profile.";
            changes.Add(new PlannedChange(tweak.Name, tweak.Source, reading.Current, tweak.Target));
            consequences.Add(tweak.Effect);
            consequences.Add("Trade-off: " + tweak.TradeOff);
            consequences.Add("The current value is backed up first, so you can revert it.");
        }
        if (tweak.RequiresRestart)
            consequences.Add("Takes effect after you restart Windows.");

        return new ChangePreview
        {
            Component = component,
            Request = request with { Arguments = args },
            Operation = op,
            Changes = changes,
            Consequences = consequences,
            RequiresElevation = tweak.RequiresElevation,
            RequiresRestart = tweak.RequiresRestart,
            RequiresConfirmation = true,
            BlockedReason = blocked,
        };
    }

    public async Task<OperationResult> ApplyAsync(ChangePreview preview, CancellationToken cancellationToken)
    {
        var tweak = tweaks.Find(preview.Component.Key) ?? throw new ArgumentException($"Unknown setting '{preview.Component.Key}'");
        if (preview.IsBlocked)
        {
            var refused = new OperationResult(OperationOutcome.Blocked, preview.BlockedReason!);
            await backups.RecordAsync(preview, refused, null, null, cancellationToken).ConfigureAwait(false);
            return refused;
        }

        if (preview.Request.OperationId == GamingModule.RevertOperation)
        {
            var id = long.Parse(preview.Request.Arguments![BackupIdArgument], CultureInfo.InvariantCulture);
            var backup = await backupStore.GetAsync(id, cancellationToken).ConfigureAwait(false)
                         ?? throw new InvalidOperationException($"Backup {id} no longer exists.");
            return await RestoreCoreAsync(tweak, backup, preview, cancellationToken).ConfigureAwait(false);
        }

        var before = tweak.Read();
        var backupId = await backups.BackupAsync(GamingModule.ModuleId, tweak.Id,
            $"{tweak.Name}: {before.Current}", before.Snapshot, cancellationToken).ConfigureAwait(false);

        OperationResult result;
        TweakReading? after = null;
        try
        {
            tweak.ApplyTarget();
            after = tweak.Read();
            if (after.AtTarget)
            {
                result = new OperationResult(OperationOutcome.Succeeded,
                    $"{tweak.Name}: {before.Current} → {after.Current}." + (tweak.RequiresRestart ? " Restart Windows to finish." : ""),
                    backupId, tweak.RequiresRestart);
            }
            else
            {
                tweak.Restore(before.Snapshot);
                result = new OperationResult(OperationOutcome.RolledBack,
                    $"{tweak.Name} did not change (still {after.Current}). The original value was put back.", backupId);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Applying {Tweak} failed", tweak.Id);
            try { tweak.Restore(before.Snapshot); } catch (Exception rex) { logger.LogError(rex, "Rollback of {Tweak} failed", tweak.Id); }
            result = new OperationResult(OperationOutcome.Failed, $"{tweak.Name} could not be changed: {ex.Message}", backupId);
        }

        await backups.RecordAsync(preview, result, before.Current, after?.Current, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<OperationResult> RestoreAsync(BackupRecord backup, CancellationToken cancellationToken)
    {
        var tweak = tweaks.Find(backup.ComponentKey) ?? throw new ArgumentException($"Unknown setting '{backup.ComponentKey}'");
        var component = GamingDiscoveryProvider.ToComponent(tweak, tweak.Read());
        var preview = new ChangePreview
        {
            Component = component,
            Request = new OperationRequest(GamingModule.RevertOperation),
            Operation = RevertOp,
        };
        var blocked = guard.Check(component, RevertOp with { RequiresElevation = tweak.RequiresElevation }, reducesFunctionality: false);
        if (blocked is not null)
            return new OperationResult(OperationOutcome.Blocked, blocked);
        return await RestoreCoreAsync(tweak, backup, preview, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult> RestoreCoreAsync(PerformanceTweak tweak, BackupRecord backup, ChangePreview preview, CancellationToken ct)
    {
        var before = tweak.Read();
        OperationResult result;
        TweakReading? after = null;
        try
        {
            var snapshot = BackupService.ReadPayload<Dictionary<string, string?>>(backup) ?? [];
            tweak.Restore(snapshot);
            after = tweak.Read();
            await backupStore.MarkRestoredAsync(backup.Id, ct).ConfigureAwait(false);
            result = new OperationResult(OperationOutcome.Succeeded,
                $"{tweak.Name}: {before.Current} → {after.Current} (reverted)." + (tweak.RequiresRestart ? " Restart Windows to finish." : ""),
                backup.Id, tweak.RequiresRestart);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reverting {Tweak} failed", tweak.Id);
            result = new OperationResult(OperationOutcome.Failed, $"{tweak.Name} could not be reverted: {ex.Message}", backup.Id);
        }
        await backups.RecordAsync(preview, result, before.Current, after?.Current, ct).ConfigureAwait(false);
        return result;
    }
}
