using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.Core.Discovery;

/// <summary>
/// Foundation of WinControl: runs each module's discovery provider in the background,
/// isolates failures per module, feeds the catalog and persists snapshots.
/// </summary>
public sealed class DiscoveryEngine : IDiscoveryEngine
{
    private readonly ISystemProfileProvider _profileProvider;
    private readonly IComponentCatalog _catalog;
    private readonly IScanSnapshotStore _snapshots;
    private readonly ILogger<DiscoveryEngine> _logger;
    private readonly ConcurrentDictionary<string, ModuleScanState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _profileLock = new(1, 1);
    private readonly int _maxParallel;

    public DiscoveryEngine(
        IEnumerable<IManagementModule> modules,
        ISystemProfileProvider profileProvider,
        IComponentCatalog catalog,
        IScanSnapshotStore snapshots,
        ILogger<DiscoveryEngine> logger,
        int maxParallel = 3)
    {
        Modules = modules.OrderBy(m => m.Descriptor.Group).ThenBy(m => m.Descriptor.Name).ToList();
        var dupes = Modules.GroupBy(m => m.Descriptor.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dupes.Count > 0)
            throw new InvalidOperationException($"Duplicate module ids: {string.Join(", ", dupes)}");

        _profileProvider = profileProvider;
        _catalog = catalog;
        _snapshots = snapshots;
        _logger = logger;
        _maxParallel = Math.Max(1, maxParallel);

        foreach (var m in Modules)
            _states[m.Descriptor.Id] = new ModuleScanState(m.Descriptor.Id, ScanStatus.NotScanned, 0, null, null, null);
    }

    public IReadOnlyList<IManagementModule> Modules { get; }

    public SystemProfile? System { get; private set; }

    public IReadOnlyList<ModuleScanState> States => Modules.Select(m => _states[m.Descriptor.Id]).ToList();

    public event EventHandler<ModuleScanState>? ModuleStateChanged;

    public event EventHandler<SystemProfile>? SystemProfileChanged;

    public IManagementModule? GetModule(string moduleId) =>
        Modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, moduleId, StringComparison.OrdinalIgnoreCase));

    public async Task<SystemProfile> RefreshSystemProfileAsync(CancellationToken cancellationToken = default)
    {
        await _profileLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var profile = await Task.Run(() => _profileProvider.GetProfileAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
            System = profile;
            SystemProfileChanged?.Invoke(this, profile);
            return profile;
        }
        finally
        {
            _profileLock.Release();
        }
    }

    public async Task ScanAllAsync(CancellationToken cancellationToken = default)
    {
        if (System is null)
            await RefreshSystemProfileAsync(cancellationToken).ConfigureAwait(false);

        using var throttle = new SemaphoreSlim(_maxParallel);
        var tasks = Modules.Select(async m =>
        {
            await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { await ScanModuleAsync(m.Descriptor.Id, cancellationToken).ConfigureAwait(false); }
            finally { throttle.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public async Task<ModuleDiscoveryResult> ScanModuleAsync(string moduleId, CancellationToken cancellationToken = default)
    {
        var module = GetModule(moduleId) ?? throw new ArgumentException($"Unknown module '{moduleId}'", nameof(moduleId));
        var system = System ?? await RefreshSystemProfileAsync(cancellationToken).ConfigureAwait(false);
        var gate = _locks.GetOrAdd(moduleId, _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var started = DateTimeOffset.UtcNow;
        var sw = Stopwatch.StartNew();
        try
        {
            var previous = _states[moduleId];
            SetState(previous with { Status = ScanStatus.Scanning, Message = "Scanning…" });

            var progress = new Progress<string>(msg => SetState(_states[moduleId] with { Message = msg }));
            ModuleDiscoveryResult result;
            try
            {
                // Run on the thread pool: providers may perform blocking WMI/registry calls.
                result = await Task.Run(
                    () => module.Discovery.DiscoverAsync(new DiscoveryContext(system, progress), cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                SetState(previous with { Status = ScanStatus.Cancelled, Message = "Cancelled" });
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Discovery failed for module {ModuleId}", moduleId);
                result = ModuleDiscoveryResult.Failed(moduleId, started, sw.Elapsed, ex.Message);
            }

            if (result.Success)
            {
                _catalog.Replace(moduleId, result.Components);
                try
                {
                    await _snapshots.SaveAsync(result, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not persist snapshot for {ModuleId}", moduleId);
                }
            }

            var status = !result.Success ? ScanStatus.Failed
                : result.Warnings.Count > 0 ? ScanStatus.CompletedWithWarnings
                : ScanStatus.Completed;

            var message = !result.Success ? result.Error
                : result.Warnings.Count > 0 ? $"{result.Warnings.Count} warning(s)"
                : null;

            SetState(new ModuleScanState(
                moduleId,
                status,
                result.Success ? result.Components.Count : previous.ComponentCount,
                DateTimeOffset.UtcNow,
                sw.Elapsed,
                message));

            _logger.LogInformation(
                "Discovery {ModuleId}: {Status}, {Count} components in {Elapsed} ms, {Warnings} warnings",
                moduleId, status, result.Components.Count, sw.ElapsedMilliseconds, result.Warnings.Count);
            foreach (var w in result.Warnings)
                _logger.LogWarning("Discovery {ModuleId} warning: {Warning}", moduleId, w);

            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    private void SetState(ModuleScanState state)
    {
        _states[state.ModuleId] = state;
        ModuleStateChanged?.Invoke(this, state);
    }
}
