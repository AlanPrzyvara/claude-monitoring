namespace ClaudeMonitoring.Core.Storage;

/// <summary>Link between a note entry and a spreadsheet row, with the content hash both sides had at the last sync.</summary>
public sealed record SheetSyncState(long EntryId, string RemoteId, string LastHash, long LastSyncedAt, string? Tab);

public sealed partial class Database
{
    /// <summary>v4: Google Sheets sync state.</summary>
    private static readonly string[] V4 =
    [
        """
        CREATE TABLE IF NOT EXISTS sheet_sync(
            entry_id INTEGER PRIMARY KEY,
            remote_id TEXT NOT NULL,
            last_hash TEXT NOT NULL,
            last_synced_at INTEGER NOT NULL,
            tab TEXT)
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ix_sheet_sync_remote ON sheet_sync(remote_id)",
    ];

    public List<SheetSyncState> LoadSheetSync() => Locked(c =>
    {
        var list = new List<SheetSyncState>();
        using var cmd = Cmd(c, "SELECT entry_id,remote_id,last_hash,last_synced_at,tab FROM sheet_sync");
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new SheetSyncState(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), Str(r, 4)));
        return list;
    });

    // one transaction: a crash between the unlink and the upsert would leave the row unlinked
    public void SaveSheetSync(SheetSyncState s) => Batch(() => Locked(c =>
    {
        using var del = Cmd(c, "DELETE FROM sheet_sync WHERE remote_id=$r AND entry_id<>$e", null, ("$r", s.RemoteId), ("$e", s.EntryId));
        del.ExecuteNonQuery();
        using var cmd = Cmd(c, """
            INSERT INTO sheet_sync(entry_id,remote_id,last_hash,last_synced_at,tab) VALUES($e,$r,$h,$t,$tab)
            ON CONFLICT(entry_id) DO UPDATE SET remote_id=excluded.remote_id,last_hash=excluded.last_hash,
                last_synced_at=excluded.last_synced_at,tab=excluded.tab
            """, null, ("$e", s.EntryId), ("$r", s.RemoteId), ("$h", s.LastHash), ("$t", s.LastSyncedAt), ("$tab", s.Tab));
        cmd.ExecuteNonQuery();
    }));

    public void DeleteSheetSync(long entryId) => Locked(c =>
    {
        using var cmd = Cmd(c, "DELETE FROM sheet_sync WHERE entry_id=$e", null, ("$e", entryId));
        cmd.ExecuteNonQuery();
    });

    /// <summary>Forgets every link (used when the spreadsheet URL changes).</summary>
    public void ClearSheetSync() => Locked(c =>
    {
        using var cmd = Cmd(c, "DELETE FROM sheet_sync");
        cmd.ExecuteNonQuery();
    });

    /// <summary>Single note entry by id (null when deleted).</summary>
    public Notes.NoteLine? LoadNoteEntry(long id) => Locked(c =>
    {
        using var cmd = Cmd(c, $"SELECT {EntryColumns} FROM note_entries WHERE id=$id", null, ("$id", id));
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadEntry(r) : null;
    });
}
