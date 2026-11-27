using System.Globalization;
using System.Text.Json;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Notes;

public enum NoteLineKind
{
    Item,
    Group,
    Note,
}

public sealed class NoteLine
{
    public string Text { get; set; } = "";
    public bool Checked { get; set; }

    public NoteLineKind Kind => NotesLogic.Classify(Text);

    public NoteLine Clone() => new() { Text = Text, Checked = Checked };
}

public sealed class NotesDocument
{
    public List<NoteLine> Lines { get; set; } = [new NoteLine()];
    public string Day { get; set; } = "";
    public bool Edited { get; set; }
}

public sealed record NotesSnapshot(string Day, List<NoteLine> Lines);

public static class NotesLogic
{
    public static string DayKey(DateTime localDate) => localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Line ending with ":" is a group title, starting with "-" is a free note, anything else is a checkbox item.</summary>
    public static NoteLineKind Classify(string text)
    {
        var t = text.Trim();
        if (t.EndsWith(':')) return NoteLineKind.Group;
        if (t.StartsWith('-')) return NoteLineKind.Note;
        return NoteLineKind.Item;
    }

    /// <summary>
    /// On a new day: snapshot the previous day (only if it was edited) and drop checked items.
    /// Returns the (possibly new) live document and the snapshot to store, if any.
    /// </summary>
    public static (NotesDocument Live, NotesSnapshot? Snapshot) Rollover(NotesDocument doc, string today)
    {
        if (doc.Day == today) return (doc, null);
        if (string.IsNullOrEmpty(doc.Day))
        {
            doc.Day = today;
            return (doc, null);
        }
        var snapshot = doc.Edited ? new NotesSnapshot(doc.Day, doc.Lines.Select(l => l.Clone()).ToList()) : null;
        var remaining = doc.Lines
            .Where(l => !(l.Kind == NoteLineKind.Item && l.Checked))
            .Select(l => l.Clone())
            .ToList();
        if (remaining.Count == 0) remaining.Add(new NoteLine());
        return (new NotesDocument { Lines = remaining, Day = today, Edited = false }, snapshot);
    }
}

/// <summary>Persists the live checklist and daily snapshots in SQLite.</summary>
public sealed class NotesStore(Database db)
{
    public NotesDocument LoadLive(DateTime todayLocal)
    {
        var doc = db.LoadNotesLive() is { } row
            ? new NotesDocument { Lines = Deserialize(row.Lines), Day = row.Day, Edited = row.Edited }
            : new NotesDocument();
        if (doc.Lines.Count == 0) doc.Lines.Add(new NoteLine());
        return EnsureToday(doc, todayLocal);
    }

    /// <summary>Applies the day rollover if needed (storing the snapshot) and returns the live document.</summary>
    public NotesDocument EnsureToday(NotesDocument doc, DateTime todayLocal)
    {
        var (live, snapshot) = NotesLogic.Rollover(doc, NotesLogic.DayKey(todayLocal));
        if (snapshot is not null) db.SaveNotesSnapshot(snapshot.Day, JsonSerializer.Serialize(snapshot.Lines));
        if (!ReferenceEquals(live, doc) || snapshot is not null) SaveLive(live);
        return live;
    }

    public void SaveLive(NotesDocument doc) => db.SaveNotesLive(JsonSerializer.Serialize(doc.Lines), doc.Day, doc.Edited);

    public List<string> SnapshotDays() => db.NotesSnapshotDays();

    public NotesSnapshot? LoadSnapshot(string day) =>
        db.LoadNotesSnapshot(day) is { } json ? new NotesSnapshot(day, Deserialize(json)) : null;

    private static List<NoteLine> Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<NoteLine>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
