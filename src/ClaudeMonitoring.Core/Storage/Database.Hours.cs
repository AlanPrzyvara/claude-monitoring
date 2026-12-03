using ClaudeMonitoring.Core.Hours;
using Microsoft.Data.Sqlite;

namespace ClaudeMonitoring.Core.Storage;

public sealed record TranscriptFileRow(string Path, string Account, long Length, long LastWrite, long Offset, string? State);

public sealed record IngestRow(string Account, long EventsOffset, long? HistoryImportedAt, long? HooksInstalledAt, string? EventsFileId);

public sealed partial class Database
{
    // ---------- transcript files ----------

    public TranscriptFileRow? GetTranscriptFile(string path) => Locked(c =>
    {
        using var cmd = Cmd(c, "SELECT path,account,length,last_write,offset,state FROM transcript_files WHERE path=$p", null, ("$p", path));
        using var r = cmd.ExecuteReader();
        return r.Read() ? new TranscriptFileRow(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), Str(r, 5)) : null;
    });

    public Dictionary<string, TranscriptFileRow> GetTranscriptFiles() => Locked(c =>
    {
        var result = new Dictionary<string, TranscriptFileRow>(StringComparer.OrdinalIgnoreCase);
        using var cmd = Cmd(c, "SELECT path,account,length,last_write,offset,state FROM transcript_files");
        using var r = cmd.ExecuteReader();
        while (r.Read()) result[r.GetString(0)] = new TranscriptFileRow(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), Str(r, 5));
        return result;
    });

    /// <summary>
    /// Saves the result of parsing a chunk of a transcript in one transaction: merges the intervals
    /// (union per session/cwd), upserts token usage and session metadata, and stores the new offset/state.
    /// </summary>
    public void SaveTranscriptChunk(TranscriptFileRow file, string account, IReadOnlyList<SessionInterval> intervals,
        IReadOnlyList<TokenUsageRecord> tokens, string? sessionId, string? title)
    {
        Locked(c =>
        {
            using var tx = c.BeginTransaction();
            foreach (var group in intervals.GroupBy(i => (i.SessionId, i.Cwd)))
            {
                MergeIntervalsCore(c, tx, account, group.Key.SessionId, group.Key.Cwd, IntervalSources.Import, group.Select(i => i.Range));
            }
            using (var cmd = Cmd(c, """
                INSERT INTO token_usage(message_id,account,session_id,cwd,ts,model,input,output,cache_read,cache_creation)
                VALUES($id,$a,$s,$cwd,$ts,$m,$i,$o,$cr,$cc)
                ON CONFLICT(message_id) DO UPDATE SET input=excluded.input, output=excluded.output,
                    cache_read=excluded.cache_read, cache_creation=excluded.cache_creation
                """, tx))
            {
                foreach (var t in tokens)
                {
                    Bind(cmd, ("$id", t.MessageId), ("$a", account), ("$s", t.SessionId), ("$cwd", t.Cwd), ("$ts", t.Ts), ("$m", t.Model),
                        ("$i", t.Input), ("$o", t.Output), ("$cr", t.CacheRead), ("$cc", t.CacheCreation));
                    cmd.ExecuteNonQuery();
                }
            }
            if (!string.IsNullOrEmpty(sessionId))
            {
                using var cmd = Cmd(c, """
                    INSERT INTO sessions(session_id,account,title,transcript_path) VALUES($s,$a,$t,$p)
                    ON CONFLICT(session_id) DO UPDATE SET title=COALESCE(excluded.title, sessions.title),
                        transcript_path=COALESCE(sessions.transcript_path, excluded.transcript_path),
                        account=COALESCE(sessions.account, excluded.account)
                    """, tx, ("$s", sessionId), ("$a", account), ("$t", title), ("$p", file.Path));
                cmd.ExecuteNonQuery();
            }
            using (var cmd = Cmd(c, """
                INSERT INTO transcript_files(path,account,length,last_write,offset,state) VALUES($p,$a,$l,$w,$o,$st)
                ON CONFLICT(path) DO UPDATE SET length=excluded.length, last_write=excluded.last_write,
                    offset=excluded.offset, state=excluded.state
                """, tx, ("$p", file.Path), ("$a", file.Account), ("$l", file.Length), ("$w", file.LastWrite), ("$o", file.Offset), ("$st", file.State)))
            {
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        });
    }

    private static void MergeIntervalsCore(SqliteConnection c, SqliteTransaction tx, string account, string sessionId, string? cwd,
        string source, IEnumerable<TimeRange> ranges)
    {
        var added = ranges.ToList();
        if (added.Count == 0) return;
        // stored intervals are disjoint and a new range only merges with one it overlaps or touches (end >= its start),
        // so intervals ending before the earliest new start stay as they are
        var min = added.Min(r => r.Start);
        var existing = new List<TimeRange>();
        using (var sel = Cmd(c, """
            SELECT start,"end" FROM intervals WHERE account=$a AND session_id=$s AND source=$src AND cwd IS $cwd AND "end" >= $min
            """, tx, ("$a", account), ("$s", sessionId), ("$src", source), ("$cwd", cwd), ("$min", min)))
        using (var r = sel.ExecuteReader())
        {
            while (r.Read()) existing.Add(new TimeRange(r.GetInt64(0), r.GetInt64(1)));
        }
        var merged = IntervalMath.Union(existing.Concat(added));
        using (var del = Cmd(c, "DELETE FROM intervals WHERE account=$a AND session_id=$s AND source=$src AND cwd IS $cwd AND \"end\" >= $min", tx,
                   ("$a", account), ("$s", sessionId), ("$src", source), ("$cwd", cwd), ("$min", min)))
        {
            del.ExecuteNonQuery();
        }
        using var ins = Cmd(c, "INSERT INTO intervals(account,session_id,cwd,start,\"end\",source) VALUES($a,$s,$cwd,$st,$en,$src)", tx,
            ("$a", account), ("$s", sessionId), ("$cwd", cwd), ("$src", source));
        foreach (var m in merged)
        {
            Bind(ins, ("$st", m.Start), ("$en", m.End));
            ins.ExecuteNonQuery();
        }
    }

    /// <summary>Replaces all hook intervals of a session (they are recomputed from its events).</summary>
    public void ReplaceHookIntervals(string account, string sessionId, IReadOnlyList<SessionInterval> intervals) => Locked(c =>
    {
        using var tx = c.BeginTransaction();
        using (var del = Cmd(c, "DELETE FROM intervals WHERE account=$a AND session_id=$s AND source='hook'", tx, ("$a", account), ("$s", sessionId)))
        {
            del.ExecuteNonQuery();
        }
        using (var ins = Cmd(c, "INSERT INTO intervals(account,session_id,cwd,start,\"end\",source) VALUES($a,$s,$cwd,$st,$en,'hook')", tx,
                   ("$a", account), ("$s", sessionId)))
        {
            foreach (var i in intervals)
            {
                Bind(ins, ("$cwd", i.Cwd), ("$st", i.Start), ("$en", i.End));
                ins.ExecuteNonQuery();
            }
        }
        tx.Commit();
    });

    public List<IntervalRow> QueryIntervals(long fromMs, long toMs) => Locked(c =>
    {
        var list = new List<IntervalRow>();
        using var cmd = Cmd(c, "SELECT account,session_id,cwd,start,\"end\",source FROM intervals WHERE start < $to AND \"end\" > $from", null,
            ("$from", fromMs), ("$to", toMs));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new IntervalRow(r.GetString(0), r.GetString(1), Str(r, 2), r.GetInt64(3), r.GetInt64(4), r.GetString(5)));
        return list;
    });

    public Dictionary<string, SessionMeta> GetSessions(IEnumerable<string> ids) => Locked(c =>
    {
        var result = new Dictionary<string, SessionMeta>(StringComparer.Ordinal);
        foreach (var chunk in ids.Distinct().Chunk(400))
        {
            using var cmd = c.CreateCommand();
            var names = new List<string>();
            for (var i = 0; i < chunk.Length; i++)
            {
                names.Add("$p" + i);
                cmd.Parameters.AddWithValue("$p" + i, chunk[i]);
            }
            cmd.CommandText = $"SELECT session_id,title,first_hook_ts FROM sessions WHERE session_id IN ({string.Join(',', names)})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) result[r.GetString(0)] = new SessionMeta(r.GetString(0), Str(r, 1), Long(r, 2));
        }
        return result;
    });

    public Dictionary<string, TokenTotals> TokenTotalsBySession(long fromMs, long toMs) => Locked(c =>
    {
        var result = new Dictionary<string, TokenTotals>(StringComparer.Ordinal);
        using var cmd = Cmd(c, """
            SELECT session_id, SUM(input), SUM(output), SUM(cache_read), SUM(cache_creation)
            FROM token_usage WHERE ts >= $from AND ts < $to AND session_id IS NOT NULL GROUP BY session_id
            """, null, ("$from", fromMs), ("$to", toMs));
        using var r = cmd.ExecuteReader();
        while (r.Read()) result[r.GetString(0)] = new TokenTotals(r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4));
        return result;
    });

    // ---------- projects ----------

    public Dictionary<string, string> LoadProjects() => Locked(c =>
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = Cmd(c, "SELECT cwd,project FROM projects");
        using var r = cmd.ExecuteReader();
        while (r.Read()) d[r.GetString(0)] = r.GetString(1);
        return d;
    });

    public void SaveProject(string cwd, string project) => Locked(c =>
    {
        using var cmd = Cmd(c, "INSERT INTO projects(cwd,project) VALUES($c,$p) ON CONFLICT(cwd) DO UPDATE SET project=excluded.project", null,
            ("$c", cwd), ("$p", project));
        cmd.ExecuteNonQuery();
    });

    // ---------- hook events / ingest ----------

    public IngestRow GetIngest(string account) => Locked(c =>
    {
        using var cmd = Cmd(c, "SELECT events_offset,history_imported_at,hooks_installed_at,events_file_id FROM ingest WHERE account=$a", null, ("$a", account));
        using var r = cmd.ExecuteReader();
        return r.Read() ? new IngestRow(account, r.GetInt64(0), Long(r, 1), Long(r, 2), Str(r, 3)) : new IngestRow(account, 0, null, null, null);
    });

    public void SaveIngest(IngestRow row) => Locked(c =>
    {
        using var cmd = Cmd(c, """
            INSERT INTO ingest(account,events_offset,history_imported_at,hooks_installed_at,events_file_id) VALUES($a,$o,$h,$hi,$f)
            ON CONFLICT(account) DO UPDATE SET events_offset=excluded.events_offset, history_imported_at=excluded.history_imported_at,
                hooks_installed_at=excluded.hooks_installed_at, events_file_id=excluded.events_file_id
            """, null, ("$a", row.Account), ("$o", row.EventsOffset), ("$h", row.HistoryImportedAt), ("$hi", row.HooksInstalledAt), ("$f", row.EventsFileId));
        cmd.ExecuteNonQuery();
    });

    /// <summary>Stores new hook events and the new file offset atomically; records each session's first hook time.</summary>
    public void InsertEvents(string account, IReadOnlyList<HookEvent> events, IngestRow ingest) => Locked(c =>
    {
        using var tx = c.BeginTransaction();
        using (var ev = Cmd(c, """
            INSERT INTO events(account,session_id,ts,event,cwd,transcript_path,tool_name,notification_type)
            VALUES($a,$s,$t,$e,$c,$p,$tn,$nt)
            """, tx, ("$a", account)))
        using (var ses = Cmd(c, """
            INSERT INTO sessions(session_id,account,transcript_path,first_hook_ts) VALUES($s,$a,$p,$t)
            ON CONFLICT(session_id) DO UPDATE SET
                first_hook_ts = CASE WHEN sessions.first_hook_ts IS NULL OR excluded.first_hook_ts < sessions.first_hook_ts
                                     THEN excluded.first_hook_ts ELSE sessions.first_hook_ts END,
                transcript_path = COALESCE(sessions.transcript_path, excluded.transcript_path)
            """, tx, ("$a", account)))
        {
            foreach (var e in events)
            {
                Bind(ev, ("$s", e.SessionId), ("$t", e.Ts), ("$e", e.Event), ("$c", e.Cwd), ("$p", e.TranscriptPath),
                    ("$tn", e.ToolName), ("$nt", e.NotificationType));
                ev.ExecuteNonQuery();
                Bind(ses, ("$s", e.SessionId), ("$p", e.TranscriptPath), ("$t", e.Ts));
                ses.ExecuteNonQuery();
            }
        }
        using (var cmd = Cmd(c, """
            INSERT INTO ingest(account,events_offset,history_imported_at,hooks_installed_at,events_file_id) VALUES($a,$o,$h,$hi,$f)
            ON CONFLICT(account) DO UPDATE SET events_offset=excluded.events_offset, events_file_id=excluded.events_file_id
            """, tx, ("$a", account), ("$o", ingest.EventsOffset), ("$h", ingest.HistoryImportedAt), ("$hi", ingest.HooksInstalledAt), ("$f", ingest.EventsFileId)))
        {
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    });

    public List<HookEvent> GetSessionEvents(string account, string sessionId) => Locked(c =>
    {
        var list = new List<HookEvent>();
        using var cmd = Cmd(c, """
            SELECT ts,event,session_id,cwd,transcript_path,tool_name,notification_type FROM events
            WHERE account=$a AND session_id=$s ORDER BY ts
            """, null, ("$a", account), ("$s", sessionId));
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new HookEvent(r.GetInt64(0), r.GetString(1), r.GetString(2), Str(r, 3), Str(r, 4), Str(r, 5), Str(r, 6)));
        return list;
    });
}
