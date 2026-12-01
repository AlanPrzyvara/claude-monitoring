using System.Globalization;
using Microsoft.Data.Sqlite;

namespace ClaudeMonitoring.Core.Storage;

public enum BackupKind { Auto, Manual, BeforeRestore }

public sealed record BackupInfo(string Path, BackupKind Kind, DateTime CreatedAt, long Size)
{
    public string FileName => System.IO.Path.GetFileName(Path);

    public string KindLabel => Kind switch
    {
        BackupKind.Manual => "manual",
        BackupKind.BeforeRestore => "antes de restaurar",
        _ => "automático",
    };
}

/// <summary>Backup settings (part of AppSettings).</summary>
public sealed class BackupSettings
{
    /// <summary>Daily automatic copy of the database.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How many automatic copies to keep (older ones are deleted).</summary>
    public int Keep { get; set; } = 7;

    public const int MinKeep = 1;
    public const int MaxKeep = 60;
}

/// <summary>
/// Copies of usage.sqlite (notes, hours, usage history) in &lt;data&gt;\backups. A copy is a consistent SQLite
/// snapshot taken with the online backup API, so it can run while the app writes.
/// <para>Restoring happens at the next start, before the database is opened: <see cref="ScheduleRestore"/> writes a
/// marker and <see cref="ApplyPendingRestore"/> swaps the files (keeping a copy of the current database first).</para>
/// </summary>
public sealed class BackupStore(string dataDir)
{
    public static readonly TimeSpan AutoInterval = TimeSpan.FromHours(24);
    private const int KeepBeforeRestore = 3;
    private const string Prefix = "usage-";
    private const string StampFormat = "yyyy-MM-dd_HHmmss";

    public string Dir => Path.Combine(dataDir, "backups");
    public string DatabasePath => Path.Combine(dataDir, "usage.sqlite");
    private string MarkerPath => Path.Combine(dataDir, "restore.pending");

    private static string KindTag(BackupKind kind) => kind switch
    {
        BackupKind.Manual => "manual",
        BackupKind.BeforeRestore => "pre-restore",
        _ => "auto",
    };

    public List<BackupInfo> List()
    {
        if (!Directory.Exists(Dir)) return [];
        var list = new List<BackupInfo>();
        foreach (var f in Directory.EnumerateFiles(Dir, Prefix + "*.sqlite"))
        {
            if (Parse(f) is { } info) list.Add(info);
        }
        return list.OrderByDescending(b => b.CreatedAt).ToList();
    }

    /// <summary>usage-&lt;kind&gt;-&lt;yyyy-MM-dd_HHmmss&gt;.sqlite → info (null for other files).</summary>
    public static BackupInfo? Parse(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (!name.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var rest = name[Prefix.Length..];
        foreach (var kind in Enum.GetValues<BackupKind>())
        {
            var tag = KindTag(kind) + "-";
            if (!rest.StartsWith(tag, StringComparison.Ordinal)) continue;
            if (!DateTime.TryParseExact(rest[tag.Length..], StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;
            long size = 0;
            try
            {
                size = new FileInfo(path).Length;
            }
            catch (IOException)
            {
            }
            return new BackupInfo(path, kind, at, size);
        }
        return null;
    }

    /// <summary>True when the newest automatic copy is older than <see cref="AutoInterval"/> (or there is none).</summary>
    public bool AutoDue(DateTime now) =>
        List().FirstOrDefault(b => b.Kind == BackupKind.Auto) is not { } last || now - last.CreatedAt >= AutoInterval;

    /// <summary>Snapshot of the live database (used by the app while it runs).</summary>
    public BackupInfo Create(Database db, BackupKind kind, DateTime now)
    {
        var path = NewPath(kind, now);
        db.BackupTo(path);
        return Parse(path)!;
    }

    /// <summary>Snapshot of a database file that is not open (before a restore).</summary>
    private BackupInfo CreateFromFile(string source, BackupKind kind, DateTime now)
    {
        var path = NewPath(kind, now);
        using (var src = Open(source, SqliteOpenMode.ReadOnly))
        using (var dst = Open(path, SqliteOpenMode.ReadWriteCreate))
        {
            src.BackupDatabase(dst);
            MakeSelfContained(dst);
        }
        return Parse(path)!;
    }

    private string NewPath(BackupKind kind, DateTime now)
    {
        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, $"{Prefix}{KindTag(kind)}-{now.ToString(StampFormat, CultureInfo.InvariantCulture)}.sqlite");
        for (var i = 1; File.Exists(path); i++)
        {
            path = Path.Combine(Dir, $"{Prefix}{KindTag(kind)}-{now.AddSeconds(i).ToString(StampFormat, CultureInfo.InvariantCulture)}.sqlite");
        }
        return path;
    }

    /// <summary>A copy is a single file: rollback journal instead of WAL (no -wal/-shm next to it, even when read).</summary>
    internal static void MakeSelfContained(SqliteConnection copy)
    {
        using var cmd = copy.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=DELETE;";
        cmd.ExecuteNonQuery();
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    /// <summary>Deletes automatic copies beyond <paramref name="keep"/> and old pre-restore copies; manual copies stay.</summary>
    public int Prune(int keep)
    {
        keep = Math.Clamp(keep, BackupSettings.MinKeep, BackupSettings.MaxKeep);
        var all = List();
        var drop = all.Where(b => b.Kind == BackupKind.Auto).Skip(keep)
            .Concat(all.Where(b => b.Kind == BackupKind.BeforeRestore).Skip(KeepBeforeRestore));
        var n = 0;
        foreach (var b in drop)
        {
            try
            {
                File.Delete(b.Path);
                n++;
            }
            catch (Exception ex)
            {
                Log.Error("backup prune failed", ex);
            }
        }
        return n;
    }

    /// <summary>Checks that a file is a readable SQLite database of this app (has the notes table).</summary>
    public static string? Validate(string path)
    {
        try
        {
            using var c = Open(path, SqliteOpenMode.ReadOnly);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check";
            if (cmd.ExecuteScalar() as string != "ok") return "O arquivo de backup está corrompido.";
            cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='note_entries'";
            if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 0) return "O arquivo não é um backup do Claude Monitoring.";
            return null;
        }
        catch (Exception ex)
        {
            return "Não foi possível ler o backup: " + ex.Message;
        }
    }

    /// <summary>Marks a backup to be restored at the next start (the app restarts right after).</summary>
    public void ScheduleRestore(BackupInfo backup)
    {
        var full = Path.GetFullPath(backup.Path);
        if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(Dir), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("O backup precisa estar na pasta de backups.");
        }
        if (Validate(full) is { } error) throw new InvalidOperationException(error);
        File.WriteAllText(MarkerPath, Path.GetFileName(full));
    }

    public bool RestorePending => File.Exists(MarkerPath);

    /// <summary>
    /// Runs at startup before the database is opened. Returns a pt-BR message for the user when a restore was
    /// attempted (success or failure), null when there was nothing to do.
    /// </summary>
    public string? ApplyPendingRestore(DateTime now)
    {
        if (!File.Exists(MarkerPath)) return null;
        string name;
        try
        {
            name = File.ReadAllText(MarkerPath).Trim();
            File.Delete(MarkerPath); // a failing restore must not loop on every start
        }
        catch (Exception ex)
        {
            Log.Error("restore marker", ex);
            return null;
        }
        var source = Path.Combine(Dir, Path.GetFileName(name));
        if (!File.Exists(source)) return "Restauração cancelada: o backup não foi encontrado.";
        if (Validate(source) is { } error) return "Restauração cancelada: " + error;
        try
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(DatabasePath)) CreateFromFile(DatabasePath, BackupKind.BeforeRestore, now); // includes the WAL
            var temp = DatabasePath + ".restoring";
            File.Copy(source, temp, overwrite: true);
            foreach (var f in new[] { DatabasePath + "-wal", DatabasePath + "-shm" }) File.Delete(f);
            File.Move(temp, DatabasePath, overwrite: true);
            Prune(int.MaxValue);
            var info = Parse(source);
            Log.Info($"database restored from {Path.GetFileName(source)}");
            return $"Backup de {info?.CreatedAt:dd/MM/yyyy HH:mm} restaurado. Uma cópia do banco anterior ficou na pasta de backups.";
        }
        catch (Exception ex)
        {
            Log.Error("restore failed", ex);
            return "Falha ao restaurar o backup: " + ex.Message;
        }
    }
}
