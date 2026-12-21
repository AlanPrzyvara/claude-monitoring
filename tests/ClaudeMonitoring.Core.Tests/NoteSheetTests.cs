using System.Text.Json;
using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Storage;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;

namespace ClaudeMonitoring.Core.Tests;

public class NoteDurationTests
{
    [Theory]
    [InlineData("2:30", 150)]
    [InlineData("02:30", 150)]
    [InlineData("150", 150)]
    [InlineData("1h30", 90)]
    [InlineData("1h", 60)]
    [InlineData("1h 05min", 65)]
    [InlineData("45min", 45)]
    [InlineData("45m", 45)]
    [InlineData(" 0:05 ", 5)]
    [InlineData("25:00", 1500)]
    public void ParsesDurations(string text, int expected)
    {
        Assert.True(NoteDurations.TryParse(text, out var m));
        Assert.Equal(expected, m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("00:00")]
    public void EmptyOrZeroIsNoDuration(string text)
    {
        Assert.True(NoteDurations.TryParse(text, out var m));
        Assert.Null(m);
    }

    [Theory]
    [InlineData("2:75")]
    [InlineData("abc")]
    [InlineData("1h75")]
    [InlineData("-5")]
    [InlineData("1:2:3")]
    public void RejectsInvalid(string text) => Assert.False(NoteDurations.TryParse(text, out _));

    [Theory]
    [InlineData(150, "02:30")]
    [InlineData(5, "00:05")]
    [InlineData(1500, "25:00")]
    [InlineData(null, "")]
    public void Formats(int? minutes, string expected) => Assert.Equal(expected, NoteDurations.Format(minutes));
}

public class NoteSheetTests
{
    private static NoteLine L(string date, string text, int? min = null, ExtraType extra = ExtraType.Normal, int order = 0, string? group = null) =>
        new() { Date = date, Text = text, DurationMinutes = min, Extra = extra, Order = order, Group = group };

    [Fact]
    public void RowsSkipGroupsAndEmptyAndSortByDate()
    {
        var rows = NoteSheet.Rows([L("2026-11-03", "b", order: 1), L("2026-11-01", "Grupo:"), L("2026-11-03", "a", order: 0), L("2026-11-02", "  ")]);
        Assert.Equal(["a", "b"], rows.Select(r => r.Text));
    }

    [Fact]
    public void TotalsSplitExtras()
    {
        var t = NoteSheet.Totals([L("d", "a", 60), L("d", "b", 30, ExtraType.Extra), L("d", "c", 45, ExtraType.ExtraNoturno), L("d", "d", null, ExtraType.Extra),
                                  L("d", "e", 20, ExtraType.ExtraFds), L("d", "f", 15, ExtraType.ExtraNoturnoFds)]);
        Assert.Equal(new NoteTotals(170, 30, 45, 20, 15), t);
    }

    [Fact]
    public void OnlyExtrasFilter()
    {
        var rows = NoteSheet.Rows([L("d", "a", 60), L("d", "b", 30, ExtraType.Extra), L("d", "c", 45, ExtraType.ExtraNoturno)], onlyExtras: true);
        Assert.Equal(["b", "c"], rows.Select(r => r.Text));
    }

    [Fact]
    public void TypeCycles()
    {
        Assert.Equal(ExtraType.Extra, NoteSheet.Next(ExtraType.Normal));
        Assert.Equal(ExtraType.ExtraNoturno, NoteSheet.Next(ExtraType.Extra));
        Assert.Equal(ExtraType.Normal, NoteSheet.Next(ExtraType.ExtraNoturno));
        Assert.Equal(ExtraType.ExtraNoturno, NoteSheet.Next(ExtraType.ExtraFds));
        Assert.Equal(ExtraType.Normal, NoteSheet.Next(ExtraType.ExtraNoturnoFds));
    }

    [Fact]
    public void WeekendExtrasFollowTheDate()
    {
        // 2026-12-04 Friday, 05 Saturday, 06 Sunday, 07 Monday
        Assert.Equal(ExtraType.ExtraFds, L("2026-12-05", "a", 60, ExtraType.Extra).Extra);
        Assert.Equal(ExtraType.ExtraNoturnoFds, L("2026-12-06", "a", 60, ExtraType.ExtraNoturno).Extra);
        Assert.Equal(ExtraType.Extra, L("2026-12-04", "a", 60, ExtraType.ExtraFds).Extra);
        Assert.Equal(ExtraType.ExtraNoturno, L("2026-12-07", "a", 60, ExtraType.ExtraNoturnoFds).Extra);
        Assert.Equal(ExtraType.Normal, L("2026-12-05", "a", 60).Extra);
        var moved = L("2026-12-04", "a", 60, ExtraType.Extra);
        moved.Date = "2026-12-05";
        Assert.Equal(ExtraType.ExtraFds, moved.Extra);
        // cycling on a weekend still reaches Normal
        var cycle = L("2026-12-05", "a", 60);
        var seen = new List<ExtraType>();
        for (var i = 0; i < 3; i++) { cycle.Extra = NoteSheet.Next(cycle.Extra); seen.Add(cycle.Extra); }
        Assert.Equal([ExtraType.ExtraFds, ExtraType.ExtraNoturnoFds, ExtraType.Normal], seen);
    }

    [Fact]
    public void RealDatePrefix()
    {
        Assert.Equal("2026-12-27", NotesLogic.RealDay("- 27/12/2026 x"));
        Assert.Equal("2026-12-27", NotesLogic.RealDay("27/12/2026[ONBOARDING] Teste"));
        Assert.Null(NotesLogic.RealDay("x"));
        Assert.Null(NotesLogic.RealDay("31/02/2026 x"));
        Assert.Null(NotesLogic.RealDay("27/12/20261 x"));
        Assert.Equal("- 27/12/2026 nota", NotesLogic.WithRealDate("- nota", "2026-12-27"));
        Assert.Equal("27/12/2026 nota", NotesLogic.WithRealDate("nota", "2026-12-27"));
        Assert.Equal("- 01/12/2026 nota", NotesLogic.WithRealDate("- 01/12/2026 nota", "2026-12-27"));
    }

    [Fact]
    public void CarryOverKeepsTheRealDayType()
    {
        // 2026-12-26 is a Saturday, 2027-01-01 a Friday
        var l = L("2026-12-26", "[ONBOARDING] Teste", 60, ExtraType.Extra);
        NotesLogic.CarryOver(l);
        Assert.Equal(("2027-01-01", "26/12/2026 [ONBOARDING] Teste", ExtraType.ExtraFds), (l.Date, l.Text, l.Extra));
        NotesLogic.CarryOver(l);
        Assert.Equal(("2027-02-01", "26/12/2026 [ONBOARDING] Teste", ExtraType.ExtraFds), (l.Date, l.Text, l.Extra));
        // without a prefix the row date decides (2027-05-01 is a Saturday); with one, the real day (Monday 28/12)
        var night = L("2026-12-28", "- noite", 30, ExtraType.ExtraNoturno);
        night.Date = "2027-05-01";
        Assert.Equal(ExtraType.ExtraNoturnoFds, night.Extra);
        night.Date = "2026-12-28";
        NotesLogic.CarryOver(night);
        Assert.Equal(("- 28/12/2026 noite", ExtraType.ExtraNoturno), (night.Text, night.Extra));
    }

    [Fact]
    public void FilterOnlyExtras()
    {
        var rows = new[] { L("2026-12-01", "a"), L("2026-12-01", "b", 60, ExtraType.Extra), L("2026-12-05", "c", 60, ExtraType.ExtraNoturno) };
        var f = new NoteFilter(OnlyExtras: true);
        Assert.False(f.IsEmpty);
        Assert.Equal(["b", "c"], NoteSheet.Filter(rows, f).Select(r => r.Text));
    }

    [Fact]
    public void PreSelectFillsUpToTheLimit()
    {
        var rows = new[]
        {
            L("2026-12-01", "a", 20 * 60, ExtraType.Extra), L("2026-12-02", "n"), L("2026-12-03", "b", 15 * 60, ExtraType.ExtraNoturno),
            L("2026-12-05", "c", 10 * 60, ExtraType.Extra), L("2026-12-06", "d", 4 * 60, ExtraType.Extra), L("2026-12-07", "e", null, ExtraType.Extra),
            L("2026-12-08", "f", 600), // normal, never selected
        };
        for (var i = 0; i < rows.Length; i++) rows[i].Id = i + 1;
        Assert.Equal([1L, 3, 5], NoteSheet.PreSelect(rows, 40 * 60).Order());
        Assert.Equal([1L, 3, 4, 5], NoteSheet.PreSelect(rows, 0).Order());
    }

    [Fact]
    public void ExtrasExportIsReplacedPerMonth()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var notes = Enumerable.Range(0, 3).Select(i => L("2026-12-0" + (i + 1), "n" + i, 60, ExtraType.Extra)).ToList();
        foreach (var n in notes) store.Save(n);
        db.SaveExtrasExport("2026-12", [notes[0].Id, notes[1].Id]);
        db.SaveExtrasExport("2027-01", [notes[0].Id]);
        db.SaveExtrasExport("2026-12", [notes[2].Id]);
        Assert.Equal([notes[2].Id], db.LoadExtrasExport("2026-12"));
        Assert.Equal([notes[0].Id], db.LoadExtrasExport("2027-01"));
        store.Delete(notes[2]);
        Assert.Empty(db.LoadExtrasExport("2026-12"));
        Assert.Empty(db.LoadExtrasExport("2025-01"));
    }

    [Fact]
    public void MoveToNextMonthSavesEveryLine()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var a = L("2026-12-27", "- a", 60, ExtraType.Extra);
        var b = L("2026-12-28", "b", 60, ExtraType.ExtraNoturno);
        store.Save(a);
        store.Save(b);
        var raised = 0;
        store.Changed += _ => raised++;
        store.MoveToNextMonth([a, b]);
        Assert.Equal(1, raised);
        var jan = store.Range(new DateTime(2027, 1, 1), new DateTime(2027, 2, 1));
        Assert.Equal(["- 27/12/2026 a", "28/12/2026 b"], jan.Select(l => l.Text));
        Assert.Equal([ExtraType.ExtraFds, ExtraType.ExtraNoturno], jan.Select(l => l.Extra));
    }

    [Fact]
    public void ReturnToRealDayUndoesCarryOver()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var a = L("2026-12-27", "- a", 60, ExtraType.Extra);
        var b = L("2026-12-28", "[ONB] b", 60, ExtraType.ExtraNoturno);
        var c = L("2027-01-05", "c", 60, ExtraType.Extra); // no prefix: stays
        foreach (var l in new[] { a, b, c }) store.Save(l);
        store.MoveToNextMonth([a, b]);
        Assert.Equal(2, store.ReturnToRealDay(store.Range(new DateTime(2027, 1, 1), new DateTime(2027, 2, 1))));
        var dec = store.Range(new DateTime(2026, 12, 1), new DateTime(2027, 1, 1));
        Assert.Equal([("2026-12-27", "- a", ExtraType.ExtraFds), ("2026-12-28", "[ONB] b", ExtraType.ExtraNoturno)],
            dec.Select(l => (l.Date, l.Text, l.Extra)));
        Assert.Equal("2027-01-05", Assert.Single(store.Range(new DateTime(2027, 1, 1), new DateTime(2027, 2, 1))).Date);
    }

    [Fact]
    public void RestorePutsBackMovedAndDeletedNotes()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var a = L("2026-12-27", "a", 60, ExtraType.Extra);
        var b = L("2026-12-28", "b", 30);
        store.Save(a);
        store.Save(b);
        var before = new[] { a.Clone(), b.Clone() };
        store.MoveToNextMonth([a]);
        store.Delete(b);
        before[1].Id = 0; // deleted: comes back as a new entry
        store.Restore(before);
        Assert.Equal([("2026-12-27", "a"), ("2026-12-28", "b")],
            store.Range(new DateTime(2026, 12, 1), new DateTime(2027, 2, 1)).Select(l => (l.Date, l.Text)));
    }

    [Fact]
    public void FileNamesAndTitles()
    {
        Assert.Equal("notas-2026-11.xlsx", NoteSheet.FileName(2026, 11, false, "xlsx"));
        Assert.Equal("extras-2026-02.pdf", NoteSheet.FileName(2026, 2, true, "pdf"));
        Assert.Equal("novembro de 2026", NoteSheet.MonthTitle(2026, 11));
    }

    [Fact]
    public void MonthRangeFiltersEntries()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        store.Save(L("2026-10-31", "outubro"));
        store.Save(L("2026-11-01", "início"));
        store.Save(L("2026-11-30", "fim"));
        store.Save(L("2026-12-01", "dezembro"));
        var (from, to) = NoteSheet.Month(2026, 11);
        Assert.Equal(["início", "fim"], store.Range(from, to).Select(e => e.Text));
    }

    private static List<NoteLine> Sample() =>
    [
        L("2026-11-03", "Revisar PR", 90, ExtraType.Normal, 0, "meu-app"),
        L("2026-11-04", "Deploy noturno", 120, ExtraType.ExtraNoturno, 0, "api-backend"),
        L("2026-11-05", "Plantão", 45, ExtraType.Extra),
    ];

    [Fact]
    public void XlsxHasFormattedRowsAndTotals()
    {
        using var ms = new MemoryStream();
        NotesExport.ToXlsx(ms, Sample(), 2026, 11, onlyExtras: false);
        ms.Position = 0;
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        Assert.Equal("Data", ws.Cell(1, 1).GetString());
        Assert.True(ws.Cell(1, 1).Style.Font.Bold);
        Assert.Equal(new DateTime(2026, 11, 3), ws.Cell(2, 1).GetDateTime());
        Assert.Equal("meu-app", ws.Cell(2, 2).GetString());
        Assert.Equal("Deploy noturno", ws.Cell(3, 3).GetString());
        Assert.Equal(90.0 / (24 * 60), ws.Cell(2, 4).Value.GetUnifiedNumber(), 6); // stored as a time value (fraction of a day)
        Assert.Equal("[h]:mm", ws.Cell(2, 4).Style.NumberFormat.Format);
        Assert.Equal("Extra noturno", ws.Cell(3, 5).GetString());
        Assert.Equal("Total", ws.Cell(6, 3).GetString());
        Assert.Equal("SUM(D2:D4)", ws.Cell(6, 4).FormulaA1);
        Assert.Equal(255.0 / (24 * 60), ws.Cell(6, 4).Value.GetUnifiedNumber(), 6);
        Assert.Equal(45.0 / (24 * 60), ws.Cell(7, 4).Value.GetUnifiedNumber(), 6);
        Assert.Equal(120.0 / (24 * 60), ws.Cell(8, 4).Value.GetUnifiedNumber(), 6);
        Assert.Equal(1, ws.SheetView.SplitRow);
    }

    [Fact]
    public void PdfIsValid()
    {
        using var ms = new MemoryStream();
        NotesExport.ToPdf(ms, Sample(), 2026, 11, onlyExtras: true);
        var bytes = ms.ToArray();
        Assert.True(bytes.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public void EmptyExportsStillWork()
    {
        using var x = new MemoryStream();
        NotesExport.ToXlsx(x, [], 2026, 11, false);
        Assert.True(x.Length > 0);
        using var p = new MemoryStream();
        NotesExport.ToPdf(p, [], 2026, 11, false);
        Assert.True(p.Length > 0);
    }
}

public class NoteEntryStoreTests
{
    [Fact]
    public void QuickNoteAppendsToLiveChecklist()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var doc = store.LoadLive(new DateTime(2026, 11, 27));
        doc.Lines = [new NoteLine { Text = "primeira" }];
        store.SaveLive(doc);
        store.AddQuick("selecionado", 30, ExtraType.Extra, new DateTime(2026, 11, 27));
        var live = store.LoadLive(new DateTime(2026, 11, 27));
        Assert.Equal(["primeira", "selecionado"], live.Lines.Select(l => l.Text));
        Assert.Equal(30, live.Lines[1].DurationMinutes);
        Assert.Equal(ExtraType.Extra, live.Lines[1].Extra);
    }

    [Fact]
    public void RolloverKeepsCheckedItemsInSpreadsheetOnly()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var doc = store.LoadLive(new DateTime(2026, 11, 26));
        doc.Lines = [new NoteLine { Text = "App:" }, new NoteLine { Text = "feito", Checked = true }, new NoteLine { Text = "pendente" }, new NoteLine()];
        store.SaveLive(doc);
        var next = store.LoadLive(new DateTime(2026, 11, 27));
        Assert.Equal(["App:", "pendente"], next.Lines.Select(l => l.Text));
        var all = store.Range(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1));
        Assert.Contains(all, e => e.Text == "feito" && !e.Live && e.Date == "2026-11-26");
        Assert.All(NoteSheet.Rows(all), r => Assert.Equal("App", r.Group));
    }

    [Fact]
    public void DeleteRemovesEntry()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var line = new NoteLine { Text = "x", Date = "2026-11-27" };
        store.Save(line);
        store.Delete(line);
        Assert.Empty(store.Range(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)));
    }

    [Fact]
    public void MigratesLegacySnapshotsAndLiveChecklist()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cm-notes-{Guid.NewGuid():N}.sqlite");
        try
        {
            using (var conn = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                string J(params (string T, bool C)[] l) => JsonSerializer.Serialize(l.Select(x => new { Text = x.T, Checked = x.C })).Replace("'", "''");
                cmd.CommandText = $"""
                    CREATE TABLE notes_live(id INTEGER PRIMARY KEY CHECK (id = 1), lines TEXT NOT NULL, day TEXT NOT NULL, edited INTEGER NOT NULL);
                    CREATE TABLE notes_snapshots(day TEXT PRIMARY KEY, lines TEXT NOT NULL);
                    CREATE TABLE kv(key TEXT PRIMARY KEY, value TEXT);
                    CREATE TABLE projects(cwd TEXT PRIMARY KEY, project TEXT NOT NULL);
                    CREATE TABLE usage_samples(ts INTEGER);
                    CREATE TABLE intervals(start INTEGER, "end" INTEGER);
                    INSERT INTO notes_snapshots VALUES('2026-11-25', '{J(("Grupo:", false), ("feito", true), ("carregado", false))}');
                    INSERT INTO notes_snapshots VALUES('2026-11-26', '{J(("Grupo:", false), ("carregado", true), ("novo", false))}');
                    INSERT INTO notes_live VALUES(1, '{J(("Grupo:", false), ("novo", false), ("hoje", false))}', '2026-11-27', 1);
                    PRAGMA user_version = 2;
                    """;
                cmd.ExecuteNonQuery();
            }
            using var db = new Database(path);
            var store = new NotesStore(db);
            var all = store.Range(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1));
            // "carregado" appears in two snapshots but is a single row dated the first day
            Assert.Single(all, e => e.Text == "carregado");
            Assert.Equal("2026-11-25", all.Single(e => e.Text == "carregado").Date);
            Assert.True(all.Single(e => e.Text == "carregado").Checked);
            Assert.Equal("2026-11-26", all.Single(e => e.Text == "novo").Date);
            Assert.Equal("2026-11-27", all.Single(e => e.Text == "hoje").Date);
            Assert.Equal("Grupo", all.Single(e => e.Text == "hoje").Group);
            var live = store.LoadLive(new DateTime(2026, 11, 27));
            Assert.Equal(["Grupo:", "novo", "hoje"], live.Lines.Select(l => l.Text));
        }
        finally
        {
            foreach (var f in new[] { path, path + "-wal", path + "-shm" })
            {
                try { File.Delete(f); } catch { /* best effort */ }
            }
        }
    }
}
