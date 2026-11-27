namespace ClaudeMonitoring.Core.Storage;

public sealed record NotesLiveRow(string Lines, string Day, bool Edited);

public sealed partial class Database
{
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

    public string? LoadNotesSnapshot(string day) => Locked(c =>
    {
        using var cmd = Cmd(c, "SELECT lines FROM notes_snapshots WHERE day=$d", null, ("$d", day));
        return cmd.ExecuteScalar() as string;
    });

    public List<string> NotesSnapshotDays() => Locked(c =>
    {
        var list = new List<string>();
        using var cmd = Cmd(c, "SELECT day FROM notes_snapshots ORDER BY day");
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    });
}
