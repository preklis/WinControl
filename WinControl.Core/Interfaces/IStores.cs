using WinControl.Core.Models;

namespace WinControl.Core.Interfaces;

/// <summary>Persists discovery runs so changes between scans can be detected.</summary>
public interface IScanSnapshotStore
{
    Task<long> SaveAsync(ModuleDiscoveryResult result, CancellationToken cancellationToken = default);

    /// <summary>The most recent successful snapshot of a module, keyed by component key -> state.</summary>
    Task<IReadOnlyDictionary<string, ComponentState>?> GetLatestStatesAsync(string moduleId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ModuleScanState>> GetLastScansAsync(CancellationToken cancellationToken = default);
}

public interface IChangeHistoryStore
{
    Task<long> AddAsync(ChangeRecord record, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChangeRecord>> GetRecentAsync(int limit = 500, CancellationToken cancellationToken = default);
}

public interface IBackupStore
{
    Task<long> AddAsync(BackupRecord backup, CancellationToken cancellationToken = default);

    Task<BackupRecord?> GetAsync(long id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BackupRecord>> GetAllAsync(CancellationToken cancellationToken = default);

    Task MarkRestoredAsync(long id, CancellationToken cancellationToken = default);
}
