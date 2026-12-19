using Microsoft.Data.Sqlite;
using WinControl.Core.Models;
using WinControl.Infrastructure.Database;

namespace WinControl.Tests.Infrastructure;

public sealed class DatabaseTests : IAsyncLifetime
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"wincontrol-test-{Guid.NewGuid():N}.db");
    private WinControlDatabase _db = null!;

    public async Task InitializeAsync()
    {
        _db = new WinControlDatabase(_path);
        await _db.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Migration_is_idempotent()
    {
        await _db.MigrateAsync();
        await using var conn = await _db.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        Assert.Equal((long)_db.SchemaVersion, (long)(await cmd.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Snapshot_round_trip()
    {
        var store = new SqliteScanSnapshotStore(_db);
        await store.SaveAsync(new ModuleDiscoveryResult
        {
            ModuleId = "services",
            StartedAt = DateTimeOffset.UtcNow,
            Duration = TimeSpan.FromMilliseconds(42),
            Components =
            [
                new ComponentInfo { ModuleId = "services", Key = "A", Name = "A", State = ComponentState.Installed | ComponentState.Running },
                new ComponentInfo { ModuleId = "services", Key = "B", Name = "B", State = ComponentState.Disabled },
            ],
        });

        var states = await store.GetLatestStatesAsync("services");
        Assert.NotNull(states);
        Assert.Equal(ComponentState.Installed | ComponentState.Running, states!["a"]);
        Assert.Equal(ComponentState.Disabled, states["B"]);

        var last = Assert.Single(await store.GetLastScansAsync());
        Assert.Equal(2, last.ComponentCount);
        Assert.Equal(ScanStatus.Completed, last.Status);
    }

    [Fact]
    public async Task Only_last_20_scans_are_kept()
    {
        var store = new SqliteScanSnapshotStore(_db);
        for (var i = 0; i < 25; i++)
            await store.SaveAsync(new ModuleDiscoveryResult { ModuleId = "m", Components = [new ComponentInfo { ModuleId = "m", Key = "k", Name = "k" }] });

        await using var conn = await _db.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM scan_runs; SELECT COUNT(*) FROM component_snapshots;";
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        Assert.Equal(20, r.GetInt32(0));
        await r.NextResultAsync();
        await r.ReadAsync();
        Assert.Equal(20, r.GetInt32(0)); // cascade delete removed old snapshot rows
    }

    [Fact]
    public async Task History_and_backups_round_trip()
    {
        var backups = new SqliteBackupStore(_db);
        var id = await backups.AddAsync(new BackupRecord { ModuleId = "services", ComponentKey = "Spooler", Description = "start type", PayloadJson = "{\"Start\":2}" });
        await backups.MarkRestoredAsync(id);
        var b = await backups.GetAsync(id);
        Assert.NotNull(b);
        Assert.True(b!.Restored);
        Assert.Equal("{\"Start\":2}", b.PayloadJson);

        var history = new SqliteChangeHistoryStore(_db);
        await history.AddAsync(new ChangeRecord
        {
            ModuleId = "services", ComponentKey = "Spooler", OperationId = "set-start-type",
            Outcome = OperationOutcome.Succeeded, Message = "ok", UserName = "u", BackupId = id,
        });
        var rec = Assert.Single(await history.GetRecentAsync());
        Assert.Equal(OperationOutcome.Succeeded, rec.Outcome);
        Assert.Equal(id, rec.BackupId);
    }
}
