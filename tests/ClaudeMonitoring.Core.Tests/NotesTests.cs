using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Tests;

public class NotesTests
{
    private static NotesDocument Doc(string day, bool edited, params (string Text, bool Checked)[] lines) => new()
    {
        Day = day,
        Edited = edited,
        Lines = lines.Select(l => new NoteLine { Text = l.Text, Checked = l.Checked }).ToList(),
    };

    [Theory]
    [InlineData("Trabalho:", NoteLineKind.Group)]
    [InlineData("  Casa:  ", NoteLineKind.Group)]
    [InlineData("- lembrar de algo", NoteLineKind.Note)]
    [InlineData("comprar pão", NoteLineKind.Item)]
    [InlineData("", NoteLineKind.Item)]
    public void ClassifiesLines(string text, NoteLineKind kind) => Assert.Equal(kind, NotesLogic.Classify(text));

    [Fact]
    public void SameDayIsUnchanged()
    {
        var d = Doc("2026-11-27", true, ("a", true));
        var (live, snap) = NotesLogic.Rollover(d, "2026-11-27");
        Assert.Same(d, live);
        Assert.Null(snap);
    }

    [Fact]
    public void RolloverSnapshotsEditedDayAndRemovesCheckedItems()
    {
        var d = Doc("2026-11-26", true, ("Projeto:", false), ("feito", true), ("pendente", false), ("- nota", false));
        var (live, snap) = NotesLogic.Rollover(d, "2026-11-27");
        Assert.NotNull(snap);
        Assert.Equal("2026-11-26", snap!.Day);
        Assert.Equal(4, snap.Lines.Count);
        Assert.Equal(["Projeto:", "pendente", "- nota"], live.Lines.Select(l => l.Text));
        Assert.Equal("2026-11-27", live.Day);
        Assert.False(live.Edited);
    }

    [Fact]
    public void RolloverWithoutEditsSkipsSnapshot()
    {
        var (live, snap) = NotesLogic.Rollover(Doc("2026-11-26", false, ("x", true)), "2026-11-27");
        Assert.Null(snap);
        Assert.Single(live.Lines);
        Assert.Equal("", live.Lines[0].Text);
    }

    [Fact]
    public void StorePersistsAndRollsOver()
    {
        using var db = new Database(":memory:");
        var store = new NotesStore(db);
        var doc = store.LoadLive(new DateTime(2026, 11, 26));
        doc.Lines = [new NoteLine { Text = "tarefa", Checked = true }, new NoteLine { Text = "outra" }];
        doc.Edited = true;
        store.SaveLive(doc);

        var next = store.LoadLive(new DateTime(2026, 11, 27));
        Assert.Equal(["outra"], next.Lines.Select(l => l.Text));
        Assert.Equal(["2026-11-26"], store.SnapshotDays());
        Assert.Equal(2, store.LoadSnapshot("2026-11-26")!.Lines.Count);
    }
}
