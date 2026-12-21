using System.Text.Json;
using ClaudeMonitoring.Core.Notes;
using Microsoft.Data.Sqlite;

namespace ClaudeMonitoring.Core.Storage;

public sealed record NotesLiveRow(string Lines, string Day, bool Edited);

public sealed partial class Database
{
    private const string NotesLiveDayKey = "notes_live_day";

    /// <summary>v3: notes as individual rows (the old notes_live / notes_snapshots tables are kept, unused).</summary>
    private static readonly string[] V3 =
    [
        """
        CREATE TABLE IF NOT EXISTS note_entries(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            date TEXT NOT NULL,
            text TEXT NOT NULL,
            duration_minutes INTEGER,
            extra_type INTEGER NOT NULL DEFAULT 0,
            kind INTEGER NOT NULL DEFAULT 0,
            checked INTEGER NOT NULL DEFAULT 0,
            ord INTEGER NOT NULL DEFAULT 0,
            live INTEGER NOT NULL DEFAULT 0,
            grp TEXT,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL)
        """,
        "CREATE INDEX IF NOT EXISTS ix_note_entries_date ON note_entries(date, ord)",
        "CREATE INDEX IF NOT EXISTS ix_note_entries_live ON note_entries(live, ord)",
    ];

    // ---------- legacy (v1/v2) checklist storage: read by the v3 migration and tests ----------

    public NotesLiveRow? LoadNotesLive() => Locked(c =>
    {
        using var cmd = Cmd(c, "SELECT lines,day,edited FROM notes_live WHERE id=1");
        using var r = cmd.ExecuteReader();
        return r.Read() ? new NotesLiveRow(r.GetString(0), r.GetString(1), r.GetInt64(2) != 0) : null;
    });

    public void SaveNotesLive(string lines, string day, bool edited) => Locked(c =>
    {
        using var cmd = Cmd(c, """
            INSERT INTO notes_live(id,lines,day,edited) VALUES(1,$l,$d,$e)
            ON CONFLICT(id) DO UPDATE SET lines=excluded.lines, day=excluded.day, edited=excluded.edited
            """, null, ("$l", lines), ("$d", day), ("$e", edited ? 1 : 0));
        cmd.ExecuteNonQuery();
    });

    public void SaveNotesSnapshot(string day, string lines) => Locked(c =>
    {
        using var cmd = Cmd(c, "INSERT INTO notes_snapshots(day,lines) VALUES($d,$l) ON CONFLICT(day) DO UPDATE SET lines=excluded.lines", null,
            ("$d", day), ("$l", lines));
        cmd.ExecuteNonQuery();
    });

    // ---------- note entries ----------

    private const string EntryColumns = "id,date,text,duration_minutes,extra_type,checked,ord,live,grp";

    private static NoteLine ReadEntry(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Date = r.GetString(1),
        Text = r.GetString(2),
        DurationMinutes = r.IsDBNull(3) ? null : (int)r.GetInt64(3),
        Extra = (ExtraType)r.GetInt64(4),
        Checked = r.GetInt64(5) != 0,
        Order = (int)r.GetInt64(6),
        Live = r.GetInt64(7) != 0,
        Group = r.IsDBNull(8) ? null : r.GetString(8),
    };

    public List<NoteLine> LoadLiveNoteEntries() => Locked(c =>
    {
        var list = new List<NoteLine>();
        using var cmd = Cmd(c, $"SELECT {EntryColumns} FROM note_entries WHERE live=1 ORDER BY ord, id");
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadEntry(r));
        return list;
    });

    /// <summary>Entries with <paramref name="fromDay"/> &lt;= date &lt; <paramref name="toDayExclusive"/>.</summary>
    public List<NoteLine> LoadNoteEntries(string fromDay, string toDayExclusive) => Locked(c =>
    {
        var list = new List<NoteLine>();
        using var cmd = Cmd(c, $"SELECT {EntryColumns} FROM note_entries WHERE date >= $f AND date < $t ORDER BY date, ord, id", null,
            ("$f", fromDay), ("$t", toDayExclusive));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadEntry(r));
        return list;
    });

    public List<string> NoteEntryDays() => Locked(c =>
    {
        var list = new List<string>();
        using var cmd = Cmd(c, "SELECT DISTINCT date FROM note_entries WHERE trim(text) <> '' ORDER BY date");
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    });

    public int MaxLiveNoteOrder() => Locked(c =>
    {
        using var cmd = Cmd(c, "SELECT COALESCE(MAX(ord), -1) FROM note_entries WHERE live=1");
        return (int)(long)cmd.ExecuteScalar()!;
    });

    /// <summary>Inserts (Id == 0, sets Id) or updates an entry.</summary>
    public void UpsertNoteEntry(NoteLine l) => Locked(c => UpsertNoteEntry(c, null, l));

    private static void UpsertNoteEntry(SqliteConnection c, SqliteTransaction? tx, NoteLine l)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        (string, object?)[] args =
        [
            ("$date", l.Date), ("$text", l.Text), ("$dur", l.DurationMinutes), ("$extra", (int)l.Extra), ("$kind", (int)l.Kind),
            ("$checked", l.Checked ? 1 : 0), ("$ord", l.Order), ("$live", l.Live ? 1 : 0), ("$grp", l.Group), ("$now", now),
        ];
        if (l.Id == 0)
        {
            using var ins = Cmd(c, """
                INSERT INTO note_entries(date,text,duration_minutes,extra_type,kind,checked,ord,live,grp,created_at,updated_at)
                VALUES($date,$text,$dur,$extra,$kind,$checked,$ord,$live,$grp,$now,$now);
                SELECT last_insert_rowid();
                """, tx, args);
            l.Id = (long)ins.ExecuteScalar()!;
            return;
        }
        using var upd = Cmd(c, """
            UPDATE note_entries SET date=$date,text=$text,duration_minutes=$dur,extra_type=$extra,kind=$kind,checked=$checked,
                ord=$ord,live=$live,grp=$grp,updated_at=$now
            WHERE id=$id AND (date<>$date OR text<>$text OR duration_minutes IS NOT $dur OR extra_type<>$extra OR checked<>$checked
                OR ord<>$ord OR live<>$live OR grp IS NOT $grp)
            """, tx, [.. args, ("$id", l.Id)]);
        upd.ExecuteNonQuery();
    }

    public void DeleteNoteEntry(long id) => Locked(c =>
    {
        // the export record goes too: SQLite may give a deleted id to the next new note
        using var cmd = Cmd(c, "DELETE FROM note_entries WHERE id=$id; DELETE FROM extra_exports WHERE entry_id=$id", null, ("$id", id));
        cmd.ExecuteNonQuery();
    });

    /// <summary>v6: notes that went into the last "apenas extras" export of each month ("yyyy-MM").</summary>
    private static readonly string[] V6 =
    [
        "CREATE TABLE IF NOT EXISTS extra_exports(month TEXT NOT NULL, entry_id INTEGER NOT NULL, PRIMARY KEY(month, entry_id))",
    ];

    /// <summary>Replaces the record of the month's last extras export.</summary>
    public void SaveExtrasExport(string month, IEnumerable<long> ids) => Batch(() => Locked(c =>
    {
        using (var del = Cmd(c, "DELETE FROM extra_exports WHERE month=$m", null, ("$m", month))) del.ExecuteNonQuery();
        foreach (var id in ids)
        {
            using var ins = Cmd(c, "INSERT OR IGNORE INTO extra_exports(month,entry_id) VALUES($m,$e)", null, ("$m", month), ("$e", id));
            ins.ExecuteNonQuery();
        }
    }));

    /// <summary>Ids of the month's last extras export (empty = never exported).</summary>
    public HashSet<long> LoadExtrasExport(string month) => Locked(c =>
    {
        var ids = new HashSet<long>();
        using var cmd = Cmd(c, "SELECT entry_id FROM extra_exports WHERE month=$m", null, ("$m", month));
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    });

    public void SetNoteEntryLive(long id, bool live) => Locked(c =>
    {
        using var cmd = Cmd(c, "UPDATE note_entries SET live=$l WHERE id=$id", null, ("$l", live ? 1 : 0), ("$id", id));
        cmd.ExecuteNonQuery();
    });

    public string? GetNotesLiveDay() => Locked(c =>
    {
        using var cmd = Cmd(c, "SELECT value FROM kv WHERE key=$k", null, ("$k", NotesLiveDayKey));
        return cmd.ExecuteScalar() as string;
    });

    public void SetNotesLiveDay(string day) => Locked(c =>
    {
        using var cmd = Cmd(c, "INSERT INTO kv(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", null,
            ("$k", NotesLiveDayKey), ("$v", day));
        cmd.ExecuteNonQuery();
    });

    /// <summary>
    /// v3 data migration: daily snapshots and the live checklist become rows. Items carried over from one day to
    /// the next (same text, still unchecked) are merged into one row dated the first day they appeared.
    /// </summary>
    private void MigrateNotesToEntries(SqliteTransaction tx)
    {
        using (var check = Cmd(_conn, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('notes_snapshots','notes_live')", tx))
        {
            if ((long)check.ExecuteScalar()! < 2) return; // nothing to migrate
        }
        var snapshots = new List<(string Day, string Json)>();
        using (var cmd = Cmd(_conn, "SELECT day,lines FROM notes_snapshots ORDER BY day", tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read()) snapshots.Add((r.GetString(0), r.GetString(1)));
        }
        NotesLiveRow? live = null;
        using (var cmd = Cmd(_conn, "SELECT lines,day,edited FROM notes_live WHERE id=1", tx))
        using (var r = cmd.ExecuteReader())
        {
            if (r.Read()) live = new NotesLiveRow(r.GetString(0), r.GetString(1), r.GetInt64(2) != 0);
        }

        var open = new Dictionary<string, NoteLine>(StringComparer.Ordinal); // unchecked rows that may be carried over
        foreach (var (day, json) in snapshots)
        {
            var lines = ParseLegacyLines(json);
            NotesLogic.AssignGroups(lines);
            for (var i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                if (string.IsNullOrWhiteSpace(l.Text)) continue;
                var key = l.Text.Trim();
                if (open.TryGetValue(key, out var existing))
                {
                    existing.Checked = l.Checked;
                    existing.Order = i;
                    existing.Group = l.Group;
                    UpsertNoteEntry(_conn, tx, existing);
                    if (l.Checked) open.Remove(key);
                    continue;
                }
                var row = new NoteLine { Date = day, Text = l.Text, Checked = l.Checked, Order = i, Live = false, Group = l.Group };
                UpsertNoteEntry(_conn, tx, row);
                if (!l.Checked && row.Kind != NoteLineKind.Group) open[key] = row;
            }
        }

        if (live is null) return;
        var liveLines = ParseLegacyLines(live.Lines);
        NotesLogic.AssignGroups(liveLines);
        for (var i = 0; i < liveLines.Count; i++)
        {
            var l = liveLines[i];
            if (string.IsNullOrWhiteSpace(l.Text)) continue;
            var key = l.Text.Trim();
            NoteLine row;
            if (open.TryGetValue(key, out var existing))
            {
                row = existing;
                open.Remove(key);
            }
            else
            {
                row = new NoteLine { Date = live.Day, Text = l.Text };
            }
            row.Checked = l.Checked;
            row.Order = i;
            row.Live = true;
            row.Group = l.Group;
            UpsertNoteEntry(_conn, tx, row);
        }
        using var kv = Cmd(_conn, "INSERT INTO kv(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", tx,
            ("$k", NotesLiveDayKey), ("$v", live.Day));
        kv.ExecuteNonQuery();
    }

    private static List<NoteLine> ParseLegacyLines(string json)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<NoteLine>>(json) ?? []).Select(l => new NoteLine { Text = l.Text ?? "", Checked = l.Checked }).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
