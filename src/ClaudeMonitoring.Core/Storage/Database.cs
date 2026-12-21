using Microsoft.Data.Sqlite;

namespace ClaudeMonitoring.Core.Storage;

/// <summary>
/// Thin wrapper around a single SQLite connection (usage.sqlite). All access is serialized with a lock;
/// callers run on background threads.
/// </summary>
public sealed partial class Database : IDisposable
{
    public const int SchemaVersion = 6;

    private readonly SqliteConnection _conn;
    private readonly object _gate = new();
    private bool _disposed;
    private bool _inBatch;

    public Database(string path)
    {
        if (path != ":memory:") Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        _conn.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("PRAGMA synchronous=NORMAL;");
        Exec("PRAGMA busy_timeout=3000;");
        Exec("PRAGMA journal_size_limit=4194304;"); // the WAL file is truncated back to 4 MiB after checkpoints
        Migrate();
    }

    public static Database OpenDefault() => new(AppPaths.DatabasePath);

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private void Migrate()
    {
        long version;
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version;";
            version = (long)(cmd.ExecuteScalar() ?? 0L);
        }
        if (version >= SchemaVersion) return;

        using var tx = _conn.BeginTransaction();
        foreach (var (target, statements) in new[] { (1, V1), (2, V2), (3, V3), (4, V4), (5, V5), (6, V6) })
        {
            if (version >= target) continue;
            foreach (var sql in statements)
            {
                using var cmd = _conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
            if (target == 3) MigrateNotesToEntries(tx);
        }
        using (var cmd = _conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = $"PRAGMA user_version = {SchemaVersion};";
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static readonly string[] V1 =
    [
        """
        CREATE TABLE IF NOT EXISTS usage_samples(
            account TEXT NOT NULL, ts INTEGER NOT NULL,
            session_pct REAL, session_resets_at INTEGER,
            weekly_pct REAL, weekly_resets_at INTEGER)
        """,
        "CREATE INDEX IF NOT EXISTS ix_usage_samples ON usage_samples(account, ts)",
        """
        CREATE TABLE IF NOT EXISTS events(
            account TEXT NOT NULL, session_id TEXT NOT NULL, ts INTEGER NOT NULL, event TEXT NOT NULL,
            cwd TEXT, transcript_path TEXT, tool_name TEXT, notification_type TEXT)
        """,
        "CREATE INDEX IF NOT EXISTS ix_events_session ON events(account, session_id, ts)",
        """
        CREATE TABLE IF NOT EXISTS intervals(
            account TEXT NOT NULL, session_id TEXT NOT NULL, cwd TEXT,
            start INTEGER NOT NULL, "end" INTEGER NOT NULL, source TEXT NOT NULL)
        """,
        "CREATE INDEX IF NOT EXISTS ix_intervals_time ON intervals(start, \"end\")",
        "CREATE INDEX IF NOT EXISTS ix_intervals_session ON intervals(account, session_id, source)",
        """
        CREATE TABLE IF NOT EXISTS sessions(
            session_id TEXT PRIMARY KEY, account TEXT, title TEXT, transcript_path TEXT, first_hook_ts INTEGER)
        """,
        "CREATE TABLE IF NOT EXISTS projects(cwd TEXT PRIMARY KEY, project TEXT NOT NULL)",
        """
        CREATE TABLE IF NOT EXISTS ingest(
            account TEXT PRIMARY KEY, events_offset INTEGER NOT NULL DEFAULT 0,
            history_imported_at INTEGER, hooks_installed_at INTEGER, events_file_id TEXT)
        """,
        """
        CREATE TABLE IF NOT EXISTS transcript_files(
            path TEXT PRIMARY KEY, account TEXT NOT NULL, length INTEGER NOT NULL, last_write INTEGER NOT NULL,
            offset INTEGER NOT NULL, state TEXT)
        """,
        """
        CREATE TABLE IF NOT EXISTS token_usage(
            message_id TEXT PRIMARY KEY, account TEXT, session_id TEXT, cwd TEXT, ts INTEGER, model TEXT,
            input INTEGER, output INTEGER, cache_read INTEGER, cache_creation INTEGER)
        """,
        "CREATE INDEX IF NOT EXISTS ix_token_usage_ts ON token_usage(ts)",
        "CREATE TABLE IF NOT EXISTS notes_live(id INTEGER PRIMARY KEY CHECK (id = 1), lines TEXT NOT NULL, day TEXT NOT NULL, edited INTEGER NOT NULL)",
        "CREATE TABLE IF NOT EXISTS notes_snapshots(day TEXT PRIMARY KEY, lines TEXT NOT NULL)",
        "CREATE TABLE IF NOT EXISTS kv(key TEXT PRIMARY KEY, value TEXT)",
    ];

    /// <summary>v2: per-project colour overrides.</summary>
    private static readonly string[] V2 =
    [
        "CREATE TABLE IF NOT EXISTS project_colors(project TEXT PRIMARY KEY COLLATE NOCASE, color TEXT NOT NULL)",
    ];

    /// <summary>v5: indexes for the usage chart (ts only) and interval range queries.</summary>
    private static readonly string[] V5 =
    [
        "CREATE INDEX IF NOT EXISTS ix_usage_samples_ts ON usage_samples(ts)",
        "CREATE INDEX IF NOT EXISTS ix_intervals_end ON intervals(\"end\")",
    ];

    // ---------- helpers ----------

    /// <summary>
    /// Runs <paramref name="action"/> as one transaction holding the lock: Database calls made inside join it, a
    /// nested Batch joins the outer one, an exception rolls everything back. Methods that open their own
    /// SqliteTransaction must not be called inside.
    /// </summary>
    public void Batch(Action action)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_inBatch)
            {
                action();
                return;
            }
            // raw BEGIN instead of BeginTransaction: commands created inside without a transaction object still run
            Exec("BEGIN IMMEDIATE;");
            _inBatch = true;
            try
            {
                action();
                Exec("COMMIT;");
            }
            catch
            {
                try
                {
                    Exec("ROLLBACK;");
                }
                catch (SqliteException)
                {
                    // SQLite already rolled back on its own
                }
                throw;
            }
            finally
            {
                _inBatch = false;
            }
        }
    }

    private T Locked<T>(Func<SqliteConnection, T> action)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return action(_conn);
        }
    }

    private void Locked(Action<SqliteConnection> action)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            action(_conn);
        }
    }

    private static SqliteCommand Cmd(SqliteConnection c, string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    /// <summary>Sets the parameters of a reused command, so a loop runs one prepared statement.</summary>
    private static void Bind(SqliteCommand cmd, params (string Name, object? Value)[] args)
    {
        foreach (var (n, v) in args)
        {
            if (cmd.Parameters.Contains(n)) cmd.Parameters[n].Value = v ?? DBNull.Value;
            else cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        }
    }

    private static string? Str(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static long? Long(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

    // ---------- kv ----------

    public string? GetValue(string key) => Locked(c =>
    {
        using var cmd = Cmd(c, "SELECT value FROM kv WHERE key=$k", null, ("$k", key));
        return cmd.ExecuteScalar() as string;
    });

    public void SetValue(string key, string? value) => Locked(c =>
    {
        using var cmd = value is null
            ? Cmd(c, "DELETE FROM kv WHERE key=$k", null, ("$k", key))
            : Cmd(c, "INSERT INTO kv(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", null, ("$k", key), ("$v", value));
        cmd.ExecuteNonQuery();
    });

    // ---------- usage samples ----------

    public void AddUsageSample(string account, DateTimeOffset ts, Usage.UsageData data) => Locked(c =>
    {
        using var cmd = Cmd(c,
            "INSERT INTO usage_samples(account,ts,session_pct,session_resets_at,weekly_pct,weekly_resets_at) VALUES($a,$t,$sp,$sr,$wp,$wr)",
            null,
            ("$a", account), ("$t", ts.ToUnixTimeMilliseconds()),
            ("$sp", data.Session?.Utilization), ("$sr", data.Session?.ResetsAt?.ToUnixTimeMilliseconds()),
            ("$wp", data.Weekly?.Utilization), ("$wr", data.Weekly?.ResetsAt?.ToUnixTimeMilliseconds()));
        cmd.ExecuteNonQuery();
    });

    /// <summary>Consistent copy of the whole database into <paramref name="path"/> (SQLite online backup).</summary>
    public void BackupTo(string path) => Locked(c =>
    {
        using var dst = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        dst.Open();
        c.BackupDatabase(dst);
        BackupStore.MakeSelfContained(dst);
    });

    /// <summary>Row counts for the diagnostics page.</summary>
    public Dictionary<string, long> TableCounts(params string[] tables) => Locked(c =>
    {
        var d = new Dictionary<string, long>();
        foreach (var t in tables)
        {
            try
            {
                using var cmd = Cmd(c, $"SELECT count(*) FROM \"{t.Replace("\"", "")}\"");
                d[t] = (long)(cmd.ExecuteScalar() ?? 0L);
            }
            catch (SqliteException)
            {
                d[t] = -1;
            }
        }
        return d;
    });

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _conn.Dispose();
        }
    }
}
