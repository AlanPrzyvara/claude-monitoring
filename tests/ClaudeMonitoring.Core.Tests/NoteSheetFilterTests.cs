using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Tests;

public class NoteSheetFilterTests
{
    private static NoteLine L(string date, string text, int? minutes = null, ExtraType extra = ExtraType.Normal, string? group = null, int order = 0) =>
        new() { Date = date, Text = text, DurationMinutes = minutes, Extra = extra, Group = group, Order = order };

    private static readonly List<NoteLine> Sample =
    [
        L("2026-12-01", "Revisão da integração", 90, ExtraType.Normal, "Projeto X"),
        L("2026-12-01", "- Reunião de alinhamento", 30, ExtraType.Extra, "Projeto Y"),
        L("2026-12-02", "Corrigir exportação", 60, ExtraType.ExtraNoturno, "Projeto X"),
        L("2026-12-02", "Ajustar layout", null, ExtraType.Normal),
    ];

    [Fact]
    public void EmptyFilterKeepsEverything()
    {
        Assert.Equal(4, NoteSheet.Filter(Sample, NoteFilter.None).Count);
        Assert.True(NoteFilter.None.IsEmpty);
        Assert.False(new NoteFilter(Extra: ExtraType.Extra).IsEmpty);
    }

    [Theory]
    [InlineData("revisao", 1)]
    [InlineData("REUNIÃO", 1)]
    [InlineData("reuniao alinhamento", 1)]
    [InlineData("projeto x", 2)]
    [InlineData("projeto", 3)]
    [InlineData("  integracao  ", 1)]
    [InlineData("nada disso", 0)]
    public void SearchIsCaseAndAccentInsensitiveOverTextAndGroup(string search, int expected) =>
        Assert.Equal(expected, NoteSheet.Filter(Sample, new NoteFilter(search)).Count);

    [Fact]
    public void FiltersByTypeAndProject()
    {
        Assert.Equal(["Corrigir exportação"], NoteSheet.Filter(Sample, new NoteFilter(Extra: ExtraType.ExtraNoturno)).Select(r => r.DisplayText));
        Assert.Equal(2, NoteSheet.Filter(Sample, new NoteFilter(Extra: ExtraType.Normal)).Count);
        Assert.Equal(2, NoteSheet.Filter(Sample, new NoteFilter(Project: "projeto x")).Count);
        Assert.Equal(["Revisão da integração"], NoteSheet.Filter(Sample, new NoteFilter("revis", ExtraType.Normal, "Projeto X")).Select(r => r.DisplayText));
    }

    [Fact]
    public void TotalsFollowTheFilter()
    {
        var t = NoteSheet.Totals(NoteSheet.Filter(Sample, new NoteFilter(Project: "Projeto X")));
        Assert.Equal(150, t.TotalMinutes);
        Assert.Equal(0, t.ExtraMinutes);
        Assert.Equal(60, t.NightMinutes);
    }

    [Fact]
    public void ProjectsAreDistinctAndSorted()
    {
        var rows = Sample.Append(L("2026-12-03", "x", group: "projeto x")).Append(L("2026-12-03", "y", group: " "));
        Assert.Equal(["Projeto X", "Projeto Y"], NoteSheet.Projects(rows));
    }

    [Fact]
    public void FoldRemovesAccentsAndCase() => Assert.Equal("acao e reuniao", NoteSheet.Fold("  Ação   É\tReunião "));

    [Fact]
    public void DayHeadersGroupRowsWithSubtotals()
    {
        var items = NoteSheet.WithDayHeaders(Sample);
        Assert.Equal(6, items.Count);
        Assert.Equal(new NoteDayHeader("2026-12-01", 2, 120), items[0]);
        Assert.Same(Sample[0], items[1]);
        Assert.Same(Sample[1], items[2]);
        Assert.Equal(new NoteDayHeader("2026-12-02", 2, 60), items[3]);
        Assert.Same(Sample[3], items[5]);
        Assert.Empty(NoteSheet.WithDayHeaders([]));
    }

    [Fact]
    public void DayHeaderLabel()
    {
        Assert.Equal("Ter, 01/12 · 3 anotações · 05:30", NoteSheet.DayHeaderLabel(new NoteDayHeader("2026-12-01", 3, 330)));
        Assert.Equal("Qua, 02/12 · 1 anotação", NoteSheet.DayHeaderLabel(new NoteDayHeader("2026-12-02", 1, 0)));
    }

    [Fact]
    public void DuplicateIsListedRightAfterTheOriginal()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var a = L("2026-12-01", "primeira", 30, ExtraType.Extra, "Projeto X", order: 0);
        var b = L("2026-12-01", "segunda", order: 1);
        store.Save(a);
        store.Save(b);
        var copy = store.Duplicate(a);
        Assert.NotEqual(a.Id, copy.Id);
        var rows = NoteSheet.Rows(store.Range(new DateTime(2026, 12, 1), new DateTime(2026, 12, 2)));
        Assert.Equal(["primeira", "primeira", "segunda"], rows.Select(r => r.Text));
        Assert.Equal(copy.Id, rows[1].Id);
        Assert.Equal((30, ExtraType.Extra, "Projeto X"), (rows[1].DurationMinutes!.Value, rows[1].Extra, rows[1].Group!));
    }
}

public class NoteHoursTests
{
    [Fact]
    public void BalanceComparesClaudeTimeWithNotedDurations()
    {
        List<NoteLine> notes =
        [
            new() { Date = "2026-12-01", Text = "a", DurationMinutes = 180 },
            new() { Date = "2026-12-01", Text = "b", DurationMinutes = 60 },
            new() { Date = "2026-12-01", Text = "Grupo:", DurationMinutes = 999 }, // group titles do not count
            new() { Date = "2026-12-01", Text = "c" },
        ];
        var b = NoteHours.Balance((6 * 60 + 30) * 60_000L, notes);
        Assert.Equal(390, b.ClaudeMinutes);
        Assert.Equal(240, b.AnnotatedMinutes);
        Assert.Equal(150, b.UnannotatedMinutes);
        Assert.Equal("Claude Code neste dia: 6h30 · anotado: 4h00 · sem anotação: 2h30", NoteHours.DayLine(b));
        Assert.Equal(150, NoteHours.Suggestion(b));
    }

    [Fact]
    public void MoreNotedThanTrackedIsNeverNegative()
    {
        var b = NoteHours.Balance(30 * 60_000L, [new NoteLine { Date = "2026-12-01", Text = "a", DurationMinutes = 60 }]);
        Assert.Equal(0, b.UnannotatedMinutes);
        Assert.Null(NoteHours.Suggestion(b));
    }

    [Fact]
    public void NoClaudeTimeHidesTheLine() => Assert.Null(NoteHours.DayLine(NoteHours.Balance(0, [])));

    [Theory]
    [InlineData(4, null)]
    [InlineData(5, 5)]
    [InlineData(125, 125)]
    public void SuggestionNeedsAtLeastFiveMinutes(int unannotated, int? expected) =>
        Assert.Equal(expected, NoteHours.Suggestion(NoteHours.Balance(unannotated * 60_000L, [])));

    [Fact]
    public void ClaudeTimeIsRoundedToTheMinute() => Assert.Equal(2, NoteHours.Balance(90_000, []).ClaudeMinutes);

    [Theory]
    [InlineData(0, "0h00")]
    [InlineData(45, "0h45")]
    [InlineData(390, "6h30")]
    [InlineData(-5, "0h00")]
    public void ShortFormat(int minutes, string expected) => Assert.Equal(expected, NoteHours.Short(minutes));
}
