using System.Globalization;
using System.Text.Json.Serialization;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Notes;

public enum NoteLineKind
{
    Item,
    Group,
    Note,
}

/// <summary>
/// Kind of hours of a note in the spreadsheet: normal, overtime or night overtime, on weekdays (50%) or on the weekend
/// (FDS, 100%). The FDS variants are not picked by hand: <see cref="NoteLine.Extra"/> follows the note's date.
/// </summary>
public enum ExtraType
{
    Normal = 0,
    Extra = 1,
    ExtraNoturno = 2,
    ExtraFds = 3,
    ExtraNoturnoFds = 4,
}

/// <summary>
/// One note entry (a row of <c>note_entries</c>). The daily checklist shows the <see cref="Live"/> entries; the
/// spreadsheet lists every entry by <see cref="Date"/> (the day it was noted).
/// </summary>
public sealed class NoteLine
{
    /// <summary>Database id (0 = not stored yet).</summary>
    public long Id { get; set; }

    public string Text { get; set; } = "";
    public bool Checked { get; set; }

    /// <summary>Day it was noted, "yyyy-MM-dd" (empty = today when saved).</summary>
    public string Date { get; set; } = "";

    public int? DurationMinutes { get; set; }
    private ExtraType _extra;

    /// <summary>
    /// Extra / Extra noturno become their FDS variant on Saturday and Sunday (and back on weekdays), by the day the
    /// task was done: the "dd/mm/aaaa" at the start of the text (a note sent to the next month), else <see cref="Date"/>.
    /// </summary>
    public ExtraType Extra
    {
        get => NoteSheet.ForDate(_extra, NotesLogic.RealDay(Text) ?? Date);
        set => _extra = value;
    }

    /// <summary>Shown in the live checklist.</summary>
    public bool Live { get; set; } = true;

    /// <summary>Title of the group (line ending with ":") above this line in the checklist, if any.</summary>
    public string? Group { get; set; }

    public int Order { get; set; }

    [JsonIgnore]
    public NoteLineKind Kind => NotesLogic.Classify(Text);

    /// <summary>Text without the "- " prefix of free notes / ":" of group titles.</summary>
    [JsonIgnore]
    public string DisplayText => NotesLogic.DisplayText(Text);

    public NoteLine Clone() => new()
    {
        Id = Id, Text = Text, Checked = Checked, Date = Date, DurationMinutes = DurationMinutes, Extra = Extra,
        Live = Live, Group = Group, Order = Order,
    };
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

    public static DateTime ParseDay(string day) => DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Line ending with ":" is a group title, starting with "-" is a free note, anything else is a checkbox item.</summary>
    public static NoteLineKind Classify(string text)
    {
        var t = text.Trim();
        if (t.EndsWith(':')) return NoteLineKind.Group;
        if (t.StartsWith('-')) return NoteLineKind.Note;
        return NoteLineKind.Item;
    }

    public static string DisplayText(string text)
    {
        var t = text.Trim();
        return Classify(t) switch
        {
            NoteLineKind.Note => t.TrimStart('-').TrimStart(),
            NoteLineKind.Group => t.TrimEnd(':').TrimEnd(),
            _ => t,
        };
    }

    /// <summary>"yyyy-MM-dd" of a "dd/mm/aaaa" at the start of the note text (space after it optional), or null.</summary>
    public static string? RealDay(string text)
    {
        var t = DisplayText(text);
        if (t.Length < 10 || (t.Length > 10 && char.IsDigit(t[10]))) return null;
        return DateTime.TryParseExact(t[..10], "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? DayKey(d) : null;
    }

    /// <summary>The text with "dd/mm/aaaa " of <paramref name="day"/> in front (after the "- " of a free note); unchanged if it already has one.</summary>
    public static string WithRealDate(string text, string day)
    {
        if (RealDay(text) is not null) return text;
        var date = ParseDay(day).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        return Classify(text) == NoteLineKind.Note ? $"- {date} {DisplayText(text)}" : $"{date} {text.Trim()}";
    }

    /// <summary>Sends a note to day 01 of the month after its date, keeping the day it was done at the start of the text.</summary>
    public static void CarryOver(NoteLine line)
    {
        var d = ParseDay(line.Date);
        line.Text = WithRealDate(line.Text, line.Date);
        line.Date = DayKey(new DateTime(d.Year, d.Month, 1).AddMonths(1));
    }

    /// <summary>Undoes <see cref="CarryOver"/>: back to the "dd/mm/aaaa" day at the start of the text, without it. False when there is none.</summary>
    public static bool ReturnToRealDay(NoteLine line)
    {
        if (RealDay(line.Text) is not { } day) return false;
        var rest = DisplayText(line.Text)[10..].TrimStart();
        line.Text = Classify(line.Text) == NoteLineKind.Note ? "- " + rest : rest;
        line.Date = day;
        return true;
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

    /// <summary>Sets <see cref="NoteLine.Group"/> from the group titles above each line.</summary>
    public static void AssignGroups(IList<NoteLine> lines)
    {
        string? group = null;
        foreach (var l in lines)
        {
            if (l.Kind == NoteLineKind.Group)
            {
                group = string.IsNullOrWhiteSpace(l.Text) ? null : DisplayText(l.Text);
                l.Group = null;
            }
            else if (group is not null)
            {
                // lines without a title above keep their group (e.g. a project set in the spreadsheet)
                l.Group = group;
            }
        }
    }
}

/// <summary>
/// Notes persisted as rows (<c>note_entries</c>). The live checklist is the set of live entries; on a new day
/// checked items stop being live (they stay in the spreadsheet) and empty lines are dropped.
/// </summary>
public sealed class NotesStore(Database db)
{
    /// <summary>Raised after any change, with the object that made it (views ignore their own changes).</summary>
    public event Action<object?>? Changed;

    public Database Database => db;

    // thread running Batch (0 = none): its changes are reported once at the end, other threads' as usual
    private int _batchThread;
    private bool _batchChanged;

    /// <summary>
    /// Runs <paramref name="apply"/> (Save/Delete calls) as one database transaction and raises <see cref="Changed"/>
    /// once at the end, only if something changed. Not reentrant.
    /// </summary>
    public void Batch(Action apply, object? source = null)
    {
        var changed = false;
        db.Batch(() =>
        {
            _batchThread = Environment.CurrentManagedThreadId; // set inside the database lock: one batch at a time
            try
            {
                apply();
            }
            finally
            {
                changed = _batchChanged;
                _batchThread = 0;
                _batchChanged = false;
            }
        });
        if (changed) Changed?.Invoke(source);
    }

    private void Raise(object? source)
    {
        if (_batchThread == Environment.CurrentManagedThreadId)
        {
            _batchChanged = true;
            return;
        }
        Changed?.Invoke(source);
    }

    public NotesDocument LoadLive(DateTime todayLocal)
    {
        var lines = db.LoadLiveNoteEntries();
        var doc = new NotesDocument { Lines = lines, Day = db.GetNotesLiveDay() ?? "" };
        if (doc.Lines.Count == 0) doc.Lines.Add(new NoteLine { Date = NotesLogic.DayKey(todayLocal) });
        return EnsureToday(doc, todayLocal);
    }

    /// <summary>Applies the day rollover if needed and returns the live document.</summary>
    public NotesDocument EnsureToday(NotesDocument doc, DateTime todayLocal)
    {
        var today = NotesLogic.DayKey(todayLocal);
        if (doc.Day == today) return doc;
        var (live, _) = NotesLogic.Rollover(doc, today);
        if (!ReferenceEquals(live, doc))
        {
            var keep = live.Lines.Where(l => l.Id != 0).Select(l => l.Id).ToHashSet();
            foreach (var l in doc.Lines.Where(l => l.Id != 0 && !keep.Contains(l.Id)))
            {
                if (string.IsNullOrWhiteSpace(l.Text)) db.DeleteNoteEntry(l.Id);
                else db.SetNoteEntryLive(l.Id, false);
            }
            // drop empty placeholders carried over, but always keep one line to type in
            live.Lines.RemoveAll(l => string.IsNullOrWhiteSpace(l.Text) && l.Id != 0 && DeleteEmpty(l));
            if (live.Lines.Count == 0) live.Lines.Add(new NoteLine { Date = today });
        }
        doc.Day = today;
        live.Day = today;
        db.SetNotesLiveDay(today);
        return live;
    }

    private bool DeleteEmpty(NoteLine l)
    {
        db.DeleteNoteEntry(l.Id);
        return true;
    }

    /// <summary>Stores the live checklist (order, text, check state, groups). Does not delete anything.</summary>
    public void SaveLive(NotesDocument doc, object? source = null)
    {
        var today = string.IsNullOrEmpty(doc.Day) ? NotesLogic.DayKey(DateTime.Today) : doc.Day;
        NotesLogic.AssignGroups(doc.Lines);
        // one transaction instead of one commit per line
        db.Batch(() =>
        {
            for (var i = 0; i < doc.Lines.Count; i++)
            {
                var l = doc.Lines[i];
                l.Order = i;
                l.Live = true;
                if (string.IsNullOrEmpty(l.Date)) l.Date = today;
                db.UpsertNoteEntry(l);
            }
            if (string.IsNullOrEmpty(db.GetNotesLiveDay())) db.SetNotesLiveDay(today);
        });
        Raise(source);
    }

    /// <summary>Deletes one entry (checklist Backspace on an empty line, spreadsheet delete).</summary>
    public void Delete(NoteLine line, object? source = null)
    {
        if (line.Id == 0) return;
        db.DeleteNoteEntry(line.Id);
        line.Id = 0;
        Raise(source);
    }

    /// <summary>Inserts or updates a single entry (spreadsheet edits).</summary>
    public void Save(NoteLine line, object? source = null)
    {
        if (string.IsNullOrEmpty(line.Date)) line.Date = NotesLogic.DayKey(DateTime.Today);
        db.UpsertNoteEntry(line);
        Raise(source);
    }

    /// <summary>
    /// Copies an entry to the same day (spreadsheet "duplicar"). The copy keeps the order of the original, so it is
    /// listed right after it (ties are broken by id) both in the sheet and, for a live entry, in the checklist.
    /// </summary>
    public NoteLine Duplicate(NoteLine line, object? source = null)
    {
        var copy = line.Clone();
        copy.Id = 0;
        if (string.IsNullOrEmpty(copy.Date)) copy.Date = NotesLogic.DayKey(DateTime.Today);
        db.UpsertNoteEntry(copy);
        Raise(source);
        return copy;
    }

    /// <summary>Spreadsheet "enviar para o próximo mês": <see cref="NotesLogic.CarryOver"/> on each line, one change event.</summary>
    public void MoveToNextMonth(IEnumerable<NoteLine> lines, object? source = null) => Batch(() =>
    {
        foreach (var l in lines)
        {
            NotesLogic.CarryOver(l);
            Save(l, source);
        }
    }, source);

    /// <summary>Spreadsheet "devolver à data real": <see cref="NotesLogic.ReturnToRealDay"/> on each line; returns how many moved.</summary>
    public int ReturnToRealDay(IEnumerable<NoteLine> lines, object? source = null)
    {
        var moved = 0;
        Batch(() =>
        {
            foreach (var l in lines)
            {
                if (!NotesLogic.ReturnToRealDay(l)) continue;
                Save(l, source);
                moved++;
            }
        }, source);
        return moved;
    }

    /// <summary>
    /// Undo of a spreadsheet action: stores the copies taken before it. Copies of deleted entries come back as new
    /// entries (id 0); the others overwrite their entry.
    /// </summary>
    public void Restore(IEnumerable<NoteLine> copies, object? source = null) => Batch(() =>
    {
        foreach (var c in copies) Save(c, source);
    }, source);

    /// <summary>Appends a note to today's checklist (quick note).</summary>
    public NoteLine AddQuick(string text, int? durationMinutes, ExtraType extra, DateTime todayLocal, object? source = null)
    {
        var line = new NoteLine
        {
            Text = text.Trim(),
            Date = NotesLogic.DayKey(todayLocal),
            DurationMinutes = durationMinutes,
            Extra = extra,
            Live = true,
            Order = db.MaxLiveNoteOrder() + 1,
        };
        db.UpsertNoteEntry(line);
        Raise(source);
        return line;
    }

    /// <summary>All entries noted in [from, toExclusive), ordered by date then order.</summary>
    public List<NoteLine> Range(DateTime from, DateTime toExclusive) =>
        db.LoadNoteEntries(NotesLogic.DayKey(from), NotesLogic.DayKey(toExclusive));

    /// <summary>Past days that have notes (for the read-only history in the checklist).</summary>
    public List<string> SnapshotDays() => db.NoteEntryDays();

    public NotesSnapshot? LoadSnapshot(string day)
    {
        var d = NotesLogic.ParseDay(day);
        var lines = Range(d, d.AddDays(1)).Where(l => !string.IsNullOrWhiteSpace(l.Text)).ToList();
        return lines.Count == 0 ? null : new NotesSnapshot(day, lines);
    }
}
