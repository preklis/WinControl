using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.Infrastructure.Database;

internal static class Db
{
    public static string Ts(DateTimeOffset t) => t.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseTs(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    public static object Val(object? v) => v ?? DBNull.Value;

    public static string? Str(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}

public sealed class SqliteScanSnapshotStore(WinControlDatabase db) : IScanSnapshotStore
{
    public async Task<long> SaveAsync(ModuleDiscoveryResult result, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        using var run = conn.CreateCommand();
        run.Transaction = tx;
        run.CommandText = """
            INSERT INTO scan_runs (module_id, started_at, duration_ms, component_count, success, error, warnings)
            VALUES ($m, $s, $d, $c, $ok, $e, $w);
            SELECT last_insert_rowid();
            """;
        run.Parameters.AddWithValue("$m", result.ModuleId);
        run.Parameters.AddWithValue("$s", Db.Ts(result.StartedAt));
        run.Parameters.AddWithValue("$d", (long)result.Duration.TotalMilliseconds);
        run.Parameters.AddWithValue("$c", result.Components.Count);
        run.Parameters.AddWithValue("$ok", result.Success ? 1 : 0);
        run.Parameters.AddWithValue("$e", Db.Val(result.Error));
        run.Parameters.AddWithValue("$w", result.Warnings.Count == 0 ? DBNull.Value : JsonSerializer.Serialize(result.Warnings));
        var scanId = (long)(await run.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;

        using var ins = conn.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = "INSERT OR REPLACE INTO component_snapshots (scan_id, component_key, name, state, status_text) VALUES ($id, $k, $n, $st, $t);";
        var pId = ins.Parameters.Add("$id", SqliteType.Integer);
        var pK = ins.Parameters.Add("$k", SqliteType.Text);
        var pN = ins.Parameters.Add("$n", SqliteType.Text);
        var pS = ins.Parameters.Add("$st", SqliteType.Integer);
        var pT = ins.Parameters.Add("$t", SqliteType.Text);
        foreach (var c in result.Components)
        {
            pId.Value = scanId;
            pK.Value = c.Key;
            pN.Value = c.Name;
            pS.Value = (int)c.State;
            pT.Value = c.StatusText;
            await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Keep the last 20 runs per module to bound database growth.
        using var prune = conn.CreateCommand();
        prune.Transaction = tx;
        prune.CommandText = """
            DELETE FROM scan_runs WHERE module_id = $m AND id NOT IN
              (SELECT id FROM scan_runs WHERE module_id = $m ORDER BY id DESC LIMIT 20);
            """;
        prune.Parameters.AddWithValue("$m", result.ModuleId);
        await prune.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return scanId;
    }

    public async Task<IReadOnlyDictionary<string, ComponentState>?> GetLatestStatesAsync(string moduleId, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT s.component_key, s.state FROM component_snapshots s
            WHERE s.scan_id = (SELECT id FROM scan_runs WHERE module_id = $m AND success = 1 ORDER BY id DESC LIMIT 1);
            """;
        cmd.Parameters.AddWithValue("$m", moduleId);
        var map = new Dictionary<string, ComponentState>(StringComparer.OrdinalIgnoreCase);
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
            map[r.GetString(0)] = (ComponentState)r.GetInt32(1);
        return map.Count == 0 ? null : map;
    }

    public async Task<IReadOnlyList<ModuleScanState>> GetLastScansAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT module_id, started_at, duration_ms, component_count, success, error FROM scan_runs r
            WHERE id = (SELECT MAX(id) FROM scan_runs WHERE module_id = r.module_id);
            """;
        var list = new List<ModuleScanState>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ModuleScanState(
                r.GetString(0),
                r.GetInt32(4) == 1 ? ScanStatus.Completed : ScanStatus.Failed,
                r.GetInt32(3),
                Db.ParseTs(r.GetString(1)),
                TimeSpan.FromMilliseconds(r.GetInt64(2)),
                Db.Str(r, 5)));
        }
        return list;
    }
}

public sealed class SqliteChangeHistoryStore(WinControlDatabase db) : IChangeHistoryStore
{
    public async Task<long> AddAsync(ChangeRecord record, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO change_history (timestamp, module_id, component_key, operation_id, before_json, after_json, outcome, message, user_name, elevated, backup_id)
            VALUES ($ts, $m, $k, $op, $b, $a, $o, $msg, $u, $el, $bk);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$ts", Db.Ts(record.Timestamp == default ? DateTimeOffset.UtcNow : record.Timestamp));
        cmd.Parameters.AddWithValue("$m", record.ModuleId);
        cmd.Parameters.AddWithValue("$k", record.ComponentKey);
        cmd.Parameters.AddWithValue("$op", record.OperationId);
        cmd.Parameters.AddWithValue("$b", Db.Val(record.BeforeJson));
        cmd.Parameters.AddWithValue("$a", Db.Val(record.AfterJson));
        cmd.Parameters.AddWithValue("$o", record.Outcome.ToString());
        cmd.Parameters.AddWithValue("$msg", record.Message);
        cmd.Parameters.AddWithValue("$u", record.UserName);
        cmd.Parameters.AddWithValue("$el", record.Elevated ? 1 : 0);
        cmd.Parameters.AddWithValue("$bk", Db.Val(record.BackupId));
        return (long)(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<IReadOnlyList<ChangeRecord>> GetRecentAsync(int limit = 500, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, timestamp, module_id, component_key, operation_id, before_json, after_json, outcome, message, user_name, elevated, backup_id
            FROM change_history ORDER BY id DESC LIMIT $l;
            """;
        cmd.Parameters.AddWithValue("$l", limit);
        var list = new List<ChangeRecord>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ChangeRecord
            {
                Id = r.GetInt64(0),
                Timestamp = Db.ParseTs(r.GetString(1)),
                ModuleId = r.GetString(2),
                ComponentKey = r.GetString(3),
                OperationId = r.GetString(4),
                BeforeJson = Db.Str(r, 5),
                AfterJson = Db.Str(r, 6),
                Outcome = Enum.TryParse<OperationOutcome>(r.GetString(7), out var o) ? o : OperationOutcome.Failed,
                Message = r.GetString(8),
                UserName = r.GetString(9),
                Elevated = r.GetInt32(10) == 1,
                BackupId = r.IsDBNull(11) ? null : r.GetInt64(11),
            });
        }
        return list;
    }
}

public sealed class SqliteBackupStore(WinControlDatabase db) : IBackupStore
{
    public async Task<long> AddAsync(BackupRecord backup, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO backups (created_at, module_id, component_key, description, payload_json, restored)
            VALUES ($c, $m, $k, $d, $p, 0);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$c", Db.Ts(backup.CreatedAt == default ? DateTimeOffset.UtcNow : backup.CreatedAt));
        cmd.Parameters.AddWithValue("$m", backup.ModuleId);
        cmd.Parameters.AddWithValue("$k", backup.ComponentKey);
        cmd.Parameters.AddWithValue("$d", backup.Description);
        cmd.Parameters.AddWithValue("$p", backup.PayloadJson);
        return (long)(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<BackupRecord?> GetAsync(long id, CancellationToken cancellationToken = default) =>
        (await QueryAsync("WHERE id = $id", id, cancellationToken).ConfigureAwait(false)).FirstOrDefault();

    public Task<IReadOnlyList<BackupRecord>> GetAllAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(string.Empty, null, cancellationToken);

    public async Task MarkRestoredAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE backups SET restored = 1 WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<BackupRecord>> QueryAsync(string where, long? id, CancellationToken cancellationToken)
    {
        await using var conn = await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT id, created_at, module_id, component_key, description, payload_json, restored FROM backups {where} ORDER BY id DESC;";
        if (id is not null)
            cmd.Parameters.AddWithValue("$id", id.Value);
        var list = new List<BackupRecord>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new BackupRecord
            {
                Id = r.GetInt64(0),
                CreatedAt = Db.ParseTs(r.GetString(1)),
                ModuleId = r.GetString(2),
                ComponentKey = r.GetString(3),
                Description = r.GetString(4),
                PayloadJson = r.GetString(5),
                Restored = r.GetInt32(6) == 1,
            });
        }
        return list;
    }
}
