using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Tests;

public sealed class BackupStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cm-backup-tests", Guid.NewGuid().ToString("N"));
    private readonly BackupStore _store;

    public BackupStoreTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new BackupStore(_dir);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static void AddNote(Database db, string text)
    {
        new NotesStore(db).Save(new NoteLine { Date = "2026-12-01", Text = text, Live = false });
    }

    private static List<string> Notes(string path)
    {
        using var db = new Database(path);
        return new NotesStore(db).Range(new DateTime(2026, 1, 1), new DateTime(2027, 1, 1)).Select(n => n.Text).ToList();
    }

    [Fact]
    public void CreatesAConsistentCopyWhileTheDatabaseIsOpen()
    {
        using var db = new Database(_store.DatabasePath);
        AddNote(db, "antes");
        var b = _store.Create(db, BackupKind.Manual, new DateTime(2026, 12, 1, 9, 30, 0));
        AddNote(db, "depois");
        Assert.Equal(BackupKind.Manual, b.Kind);
        Assert.Equal(new DateTime(2026, 12, 1, 9, 30, 0), b.CreatedAt);
        Assert.Null(BackupStore.Validate(b.Path));
        Assert.Single(Directory.GetFiles(_store.Dir)); // a single self-contained file, even after reading it
        Assert.Equal(["antes"], Notes(b.Path));
    }

    [Fact]
    public void AutoIsDueOncePerDayAndPruneKeepsTheNewest()
    {
        using var db = new Database(_store.DatabasePath);
        var t0 = new DateTime(2026, 12, 1, 8, 0, 0);
        Assert.True(_store.AutoDue(t0));
        for (var i = 0; i < 5; i++) _store.Create(db, BackupKind.Auto, t0.AddDays(i));
        _store.Create(db, BackupKind.Manual, t0);
        Assert.False(_store.AutoDue(t0.AddDays(4).AddHours(23)));
        Assert.True(_store.AutoDue(t0.AddDays(5)));

        Assert.Equal(2, _store.Prune(3));
        var left = _store.List();
        Assert.Equal(3, left.Count(b => b.Kind == BackupKind.Auto));
        Assert.Single(left, b => b.Kind == BackupKind.Manual); // manual copies are never pruned
        Assert.Equal(t0.AddDays(4), left.First(b => b.Kind == BackupKind.Auto).CreatedAt);
    }

    [Fact]
    public void RestoreSwapsTheDatabaseAtStartAndKeepsTheCurrentOne()
    {
        BackupInfo backup;
        using (var db = new Database(_store.DatabasePath))
        {
            AddNote(db, "original");
            backup = _store.Create(db, BackupKind.Auto, new DateTime(2026, 12, 1, 8, 0, 0));
            AddNote(db, "nova");
            _store.ScheduleRestore(backup);
        }
        Assert.True(_store.RestorePending);

        var message = _store.ApplyPendingRestore(new DateTime(2026, 12, 2, 10, 0, 0));
        Assert.Contains("restaurado", message);
        Assert.False(_store.RestorePending);
        Assert.Equal(["original"], Notes(_store.DatabasePath));

        var safety = Assert.Single(_store.List(), b => b.Kind == BackupKind.BeforeRestore);
        Assert.Equal(["nova", "original"], Notes(safety.Path).Order(StringComparer.Ordinal));
        Assert.Null(_store.ApplyPendingRestore(DateTime.Now)); // nothing left to do
    }

    [Fact]
    public void RefusesFilesThatAreNotBackups()
    {
        Directory.CreateDirectory(_store.Dir);
        var junk = Path.Combine(_store.Dir, "usage-manual-2026-12-01_090000.sqlite");
        File.WriteAllText(junk, "not a database");
        var info = BackupStore.Parse(junk)!;
        Assert.NotNull(BackupStore.Validate(junk));
        Assert.Throws<InvalidOperationException>(() => _store.ScheduleRestore(info));
        Assert.False(_store.RestorePending);
    }

    [Fact]
    public void ParseIgnoresOtherFiles()
    {
        Assert.Null(BackupStore.Parse(@"C:\x\usage.sqlite"));
        Assert.Null(BackupStore.Parse(@"C:\x\usage-auto-ontem.sqlite"));
        Assert.Equal(BackupKind.BeforeRestore, BackupStore.Parse(@"C:\x\usage-pre-restore-2026-12-01_080000.sqlite")!.Kind);
    }
}

public class DiagnosticsTests
{
    [Fact]
    public void RedactsPrivateData()
    {
        var text = string.Join("\n",
            @"open C:\Users\fulano\AppData\Local\ClaudeMonitoring\usage.sqlite",
            "url https://script.google.com/macros/s/AKfycbx123/exec?x=1 failed",
            "conta pessoa@exemplo.com",
            "token=abc123def",
            "Bearer sk-ant-oat01-SECRET_value");
        var r = Diagnostics.Redact(text, @"C:\Users\fulano");
        Assert.DoesNotContain("fulano", r);
        Assert.DoesNotContain("AKfycbx123", r);
        Assert.DoesNotContain("pessoa@exemplo.com", r);
        Assert.DoesNotContain("abc123def", r);
        Assert.DoesNotContain("SECRET_value", r);
        Assert.Contains(@"%USERPROFILE%\AppData", r);
    }

    [Fact]
    public void LogTailReadsBothFilesAndFlagsErrors()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cm-diag-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var log = Path.Combine(dir, "app.log");
        File.WriteAllLines(log + ".old", ["2026-12-01 08:00:00 INFO a", "2026-12-01 08:00:01 INFO b"]);
        File.WriteAllLines(log, ["2026-12-01 09:00:00 ERROR c: boom", "2026-12-01 09:00:01 INFO d"]);
        var tail = Diagnostics.LogTail(3, log);
        Assert.Equal(["2026-12-01 08:00:01 INFO b", "2026-12-01 09:00:00 ERROR c: boom", "2026-12-01 09:00:01 INFO d"], tail);
        Assert.True(Diagnostics.IsError(tail[1]));
        Assert.False(Diagnostics.IsError(tail[0]));
        Directory.Delete(dir, true);
    }
}
