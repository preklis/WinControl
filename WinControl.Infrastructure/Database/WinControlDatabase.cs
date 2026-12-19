using Microsoft.Data.Sqlite;

namespace WinControl.Infrastructure.Database;

/// <summary>Owns the SQLite file and its schema. Schema changes are appended as numbered migrations.</summary>
public sealed class WinControlDatabase
{
    private static readonly string[] Migrations =
    [
        // 1: initial schema
        """
        CREATE TABLE scan_runs (
            id              INTEGER PRIMARY KEY AUTOINCREMENT,
            module_id       TEXT    NOT NULL,
            started_at      TEXT    NOT NULL,
            duration_ms     INTEGER NOT NULL,
            component_count INTEGER NOT NULL,
            success         INTEGER NOT NULL,
            error           TEXT,
            warnings        TEXT
        );
        CREATE INDEX ix_scan_runs_module ON scan_runs(module_id, id DESC);

        CREATE TABLE component_snapshots (
            scan_id       INTEGER NOT NULL REFERENCES scan_runs(id) ON DELETE CASCADE,
            component_key TEXT    NOT NULL,
            name          TEXT    NOT NULL,
            state         INTEGER NOT NULL,
            status_text   TEXT,
            PRIMARY KEY (scan_id, component_key)
        );

        CREATE TABLE change_history (
            id            INTEGER PRIMARY KEY AUTOINCREMENT,
            timestamp     TEXT    NOT NULL,
            module_id     TEXT    NOT NULL,
            component_key TEXT    NOT NULL,
            operation_id  TEXT    NOT NULL,
            before_json   TEXT,
            after_json    TEXT,
            outcome       TEXT    NOT NULL,
            message       TEXT    NOT NULL,
            user_name     TEXT    NOT NULL,
            elevated      INTEGER NOT NULL,
            backup_id     INTEGER
        );
        CREATE INDEX ix_change_history_ts ON change_history(timestamp DESC);

        CREATE TABLE backups (
            id            INTEGER PRIMARY KEY AUTOINCREMENT,
            created_at    TEXT    NOT NULL,
            module_id     TEXT    NOT NULL,
            component_key TEXT    NOT NULL,
            description   TEXT    NOT NULL,
            payload_json  TEXT    NOT NULL,
            restored      INTEGER NOT NULL DEFAULT 0
        );
        """,
    ];

    public WinControlDatabase(string path)
    {
        DatabasePath = path;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
        }.ToString();
    }

    public string DatabasePath { get; }

    public string ConnectionString { get; }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinControl", "wincontrol.db");

    public int SchemaVersion => Migrations.Length;

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;";
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return conn;
    }

    /// <summary>Creates or upgrades the schema. Safe to call repeatedly.</summary>
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        using var get = conn.CreateCommand();
        get.CommandText = "PRAGMA user_version;";
        var current = Convert.ToInt32(await get.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));

        for (var v = current; v < Migrations.Length; v++)
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = Migrations[v] + $"\nPRAGMA user_version = {v + 1};";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
