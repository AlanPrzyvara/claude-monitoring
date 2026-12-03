using System.Text;
using System.Text.Json;
using ClaudeMonitoring.Core.Hours;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Tests;

public class TranscriptIntervalTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static long Ms(double minutes) => T0.AddMinutes(minutes).ToUnixTimeMilliseconds();

    private static string Line(string type, double minutes, string? uuid = null, bool prompt = false, bool toolResult = false,
        bool sidechain = false, bool meta = false, string session = "s1", string cwd = @"C:\work\app", object? extra = null)
    {
        var d = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["uuid"] = uuid ?? Guid.NewGuid().ToString(),
            ["timestamp"] = T0.AddMinutes(minutes).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            ["sessionId"] = session,
            ["cwd"] = cwd,
        };
        if (prompt) d["promptId"] = "p-" + minutes;
        if (toolResult) d["toolUseResult"] = new { ok = true };
        if (sidechain) d["isSidechain"] = true;
        if (meta) d["isMeta"] = true;
        if (extra is not null)
        {
            foreach (var p in extra.GetType().GetProperties()) d[p.Name] = p.GetValue(extra);
        }
        return JsonSerializer.Serialize(d);
    }

    private static List<SessionInterval> Run(params string[] lines)
    {
        var b = new TranscriptIntervalBuilder("file-session");
        foreach (var l in lines) b.ProcessLine(l);
        return b.AllIntervals().ToList();
    }

    [Fact]
    public void TurnRunsFromPromptToLastActivityBeforeNextPrompt()
    {
        var r = Run(
            Line("user", 0, prompt: true),
            Line("assistant", 1),
            Line("user", 2, toolResult: true),
            Line("assistant", 3),
            Line("user", 10, prompt: true),
            Line("assistant", 12));
        Assert.Equal(2, r.Count);
        Assert.Equal((Ms(0), Ms(3)), (r[0].Start, r[0].End));
        Assert.Equal((Ms(10), Ms(12)), (r[1].Start, r[1].End));
        Assert.All(r, i => Assert.Equal("s1", i.SessionId));
        Assert.All(r, i => Assert.Equal(@"C:\work\app", i.Cwd));
    }

    [Fact]
    public void IdleGapOverFiveMinutesSplitsTurn()
    {
        var r = Run(
            Line("user", 0, prompt: true),
            Line("assistant", 2),
            Line("assistant", 9), // 7 min gap
            Line("assistant", 10));
        Assert.Equal(2, r.Count);
        Assert.Equal((Ms(0), Ms(2)), (r[0].Start, r[0].End));
        Assert.Equal((Ms(9), Ms(10)), (r[1].Start, r[1].End));
    }

    [Fact]
    public void IgnoresSidechainMetaAndToolResultsAsPrompts()
    {
        var r = Run(
            Line("user", 0, prompt: true),
            Line("assistant", 1),
            Line("assistant", 4, sidechain: true),
            Line("user", 2, prompt: true, meta: true),     // meta: not a new turn, just activity
            Line("user", 3, prompt: true, toolResult: true)); // tool result: activity
        Assert.Single(r);
        Assert.Equal((Ms(0), Ms(3)), (r[0].Start, r[0].End));
    }

    [Fact]
    public void ActivityBeforeFirstPromptIsIgnored()
    {
        var r = Run(Line("assistant", 0), Line("assistant", 1));
        Assert.Empty(r);
    }

    [Fact]
    public void TurnDurationIsPreferred()
    {
        var r = Run(
            Line("user", 0, prompt: true),
            Line("assistant", 1),
            Line("assistant", 9), // would split heuristically
            Line("system", 10, extra: new { subtype = "turn_duration", durationMs = 600_000 }),
            Line("user", 20, prompt: true));
        Assert.Single(r);
        Assert.Equal((Ms(0), Ms(10)), (r[0].Start, r[0].End));
    }

    [Fact]
    public void DuplicateUuidsAreIgnored()
    {
        var r = Run(
            Line("user", 0, prompt: true, uuid: "a"),
            Line("assistant", 1, uuid: "b"),
            Line("assistant", 30, uuid: "b")); // duplicate uuid would otherwise extend the turn
        Assert.Single(r);
        Assert.Equal(Ms(1), r[0].End);
    }

    [Fact]
    public void TitlesPreferCustomOverAi()
    {
        var b = new TranscriptIntervalBuilder("f");
        b.ProcessLine("""{"type":"ai-title","aiTitle":"AI title"}""");
        Assert.Equal("AI title", b.Title);
        b.ProcessLine("""{"type":"custom-title","customTitle":"Mine"}""");
        b.ProcessLine("""{"type":"ai-title","aiTitle":"AI 2"}""");
        Assert.Equal("Mine", b.Title);
    }

    [Fact]
    public void IncrementalParsingWithSerializedStateMatchesOneShot()
    {
        var lines = new[]
        {
            Line("user", 0, prompt: true),
            Line("assistant", 1),
            Line("assistant", 3),
            Line("user", 20, prompt: true),
            Line("assistant", 21),
        };
        var oneShot = Run(lines);

        var b1 = new TranscriptIntervalBuilder("f");
        b1.ProcessLine(lines[0]);
        b1.ProcessLine(lines[1]);
        var json = JsonSerializer.Serialize(b1.State);
        var collected = b1.ClosedIntervals.ToList();
        var b2 = new TranscriptIntervalBuilder("f", JsonSerializer.Deserialize<TranscriptState>(json));
        foreach (var l in lines[2..]) b2.ProcessLine(l);
        collected.AddRange(b2.AllIntervals());

        Assert.Equal(oneShot.Select(i => (i.Start, i.End)), collected.Select(i => (i.Start, i.End)));
    }

    [Fact]
    public void CollectsTokenUsage()
    {
        var b = new TranscriptIntervalBuilder("f");
        b.ProcessLine(Line("assistant", 0, extra: new
        {
            message = new { id = "msg_1", model = "claude-x", usage = new { input_tokens = 10, output_tokens = 20, cache_read_input_tokens = 30, cache_creation_input_tokens = 40 } },
        }));
        var t = Assert.Single(b.Tokens);
        Assert.Equal(("msg_1", 10L, 20L, 30L, 40L), (t.MessageId, t.Input, t.Output, t.CacheRead, t.CacheCreation));
    }

    [Fact]
    public void ReadLinesStopsAtLastCompleteLine()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{\"a\":1}\r\n{\"b\":2}\n{\"partial\":");
            var lines = new List<string>();
            var offset = HoursService.ReadLines(path, 0, l => lines.Add(Encoding.UTF8.GetString(l.Span)));
            Assert.Equal(["{\"a\":1}", "{\"b\":2}"], lines);
            Assert.Equal(Encoding.UTF8.GetByteCount("{\"a\":1}\r\n{\"b\":2}\n"), offset);
            File.AppendAllText(path, "3}\n");
            lines.Clear();
            HoursService.ReadLines(path, offset, l => lines.Add(Encoding.UTF8.GetString(l.Span)));
            Assert.Equal(["{\"partial\":3}"], lines);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class HookStateMachineTests
{
    private static readonly long T0 = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static long M(double minutes) => T0 + (long)(minutes * 60_000);
    private static HookEvent E(double min, string ev, string? tool = null, string? notif = null) =>
        new(M(min), ev, "s1", @"C:\repo", null, tool, notif);

    private static List<(long, long)> Run(long now, params HookEvent[] events) =>
        HookIntervalBuilder.Build(events, now).Intervals.Select(i => (i.Start, i.End)).ToList();

    [Fact]
    public void PromptToStop()
    {
        var r = Run(M(100), E(0, "UserPromptSubmit"), E(1, "PreToolUse", "Bash"), E(2, "PostToolUse", "Bash"), E(5, "Stop"));
        Assert.Equal([(M(0), M(5))], r);
    }

    [Fact]
    public void NewPromptWithoutStopClosesAtLastActivity()
    {
        var r = Run(M(100), E(0, "UserPromptSubmit"), E(2, "PostToolUse"), E(10, "UserPromptSubmit"), E(12, "Stop"));
        Assert.Equal([(M(0), M(2)), (M(10), M(12))], r);
    }

    [Fact]
    public void SessionEndClosesAtLastActivity()
    {
        var r = Run(M(100), E(0, "UserPromptSubmit"), E(3, "PostToolUse"), E(20, "SessionEnd"));
        Assert.Equal([(M(0), M(3))], r);
    }

    [Fact]
    public void PermissionPausesAndToolActivityResumes()
    {
        var r = Run(M(100),
            E(0, "UserPromptSubmit"),
            E(1, "PermissionRequest"),
            E(4, "PostToolUse", "Bash"),
            E(6, "Notification", notif: "permission_prompt"),
            E(8, "PreToolUse", "Edit"),
            E(9, "Stop"));
        Assert.Equal([(M(0), M(1)), (M(4), M(6)), (M(8), M(9))], r);
    }

    [Fact]
    public void AskUserQuestionPauses()
    {
        var r = Run(M(100), E(0, "UserPromptSubmit"), E(2, "PreToolUse", "AskUserQuestion"), E(7, "PostToolUse", "AskUserQuestion"), E(8, "Stop"));
        Assert.Equal([(M(0), M(2)), (M(7), M(8))], r);
    }

    [Fact]
    public void OtherNotificationsDoNotPause()
    {
        var r = Run(M(100), E(0, "UserPromptSubmit"), E(2, "Notification", notif: "idle_prompt"), E(4, "Stop"));
        Assert.Equal([(M(0), M(4))], r);
    }

    [Fact]
    public void ActivityWhileIdleStartsNewInterval()
    {
        var r = Run(M(100), E(0, "UserPromptSubmit"), E(1, "Stop"), E(5, "SubagentStart"), E(6, "SubagentStop"), E(7, "Stop"));
        Assert.Equal([(M(0), M(1)), (M(5), M(7))], r);
    }

    [Fact]
    public void LongInactivityClosesAtLastActivity()
    {
        var r = Run(M(200), E(0, "UserPromptSubmit"), E(5, "PostToolUse"), E(50, "PostToolUse"), E(51, "Stop"));
        Assert.Equal([(M(0), M(5)), (M(50), M(51))], r);
    }

    [Fact]
    public void RunningSessionExtendsToNowOrClosesWhenStale()
    {
        var live = HookIntervalBuilder.Build([E(0, "UserPromptSubmit"), E(5, "PostToolUse")], M(10));
        Assert.True(live.IsRunning);
        Assert.Equal((M(0), M(10)), (live.Intervals[0].Start, live.Intervals[0].End));

        var stale = HookIntervalBuilder.Build([E(0, "UserPromptSubmit"), E(5, "PostToolUse")], M(60));
        Assert.False(stale.IsRunning);
        Assert.Equal((M(0), M(5)), (stale.Intervals[0].Start, stale.Intervals[0].End));
    }
}

public class HoursReportTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static long At(int day, int hour, int minute = 0) => new DateTimeOffset(2026, 11, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    [Fact]
    public void UnionsWithinSessionAndSumsAcrossSessions()
    {
        var rows = new List<IntervalRow>
        {
            new("acc", "s1", @"C:\a", At(2, 10), At(2, 11), "import"),
            new("acc", "s1", @"C:\a", At(2, 10, 30), At(2, 11, 30), "import"), // overlaps
            new("acc", "s2", @"C:\b", At(2, 10), At(2, 10, 30), "import"),
        };
        var report = HoursReportBuilder.Build(rows, new Dictionary<string, SessionMeta>(), cwd => cwd!.Split('\\')[^1],
            ReportPeriod.DayOf(new DateTime(2026, 11, 2)), Utc);
        Assert.Equal(TimeSpan.FromMinutes(120).TotalMilliseconds, report.TotalMs);
        Assert.Equal(2, report.Projects.Count);
        Assert.Equal("a", report.Projects[0].Name);
        Assert.Equal(24, report.Buckets.Count);
        Assert.Equal(TimeSpan.FromMinutes(90).TotalMilliseconds, report.Buckets[10].TotalMs);
        Assert.Equal(TimeSpan.FromMinutes(30).TotalMilliseconds, report.Buckets[11].TotalMs);
    }

    [Fact]
    public void ClipsToPeriodAndUsesDailyBucketsForWeek()
    {
        var rows = new List<IntervalRow> { new("acc", "s1", null, At(1, 23), At(2, 1), "hook") }; // Sun 23:00 -> Mon 01:00
        var week = ReportPeriod.WeekOf(new DateTime(2026, 11, 4));
        Assert.Equal(new DateTime(2026, 11, 2), week.Start); // Monday
        var report = HoursReportBuilder.Build(rows, new Dictionary<string, SessionMeta>(), _ => "p", week, Utc);
        Assert.Equal(7, report.Buckets.Count);
        Assert.Equal(TimeSpan.FromHours(1).TotalMilliseconds, report.TotalMs);
        Assert.Equal(TimeSpan.FromHours(1).TotalMilliseconds, report.Buckets[0].TotalMs);
    }

    [Fact]
    public void ImportIntervalsCutAtFirstHookEvent()
    {
        var rows = new List<IntervalRow>
        {
            new("acc", "s1", null, At(2, 10), At(2, 12), "import"),
            new("acc", "s1", null, At(2, 11), At(2, 11, 30), "hook"),
        };
        var meta = new Dictionary<string, SessionMeta> { ["s1"] = new("s1", "t", At(2, 11)) };
        var report = HoursReportBuilder.Build(rows, meta, _ => "p", ReportPeriod.DayOf(new DateTime(2026, 11, 2)), Utc);
        Assert.Equal(TimeSpan.FromMinutes(90).TotalMilliseconds, report.TotalMs);
        Assert.Equal("t", report.Projects[0].Sessions[0].Title);
    }

    [Fact]
    public void AccountAndProjectFilters()
    {
        var rows = new List<IntervalRow>
        {
            new("a", "s1", "x", At(2, 10), At(2, 11), "hook"),
            new("b", "s2", "y", At(2, 10), At(2, 12), "hook"),
        };
        var meta = new Dictionary<string, SessionMeta>();
        var day = ReportPeriod.DayOf(new DateTime(2026, 11, 2));
        var onlyB = HoursReportBuilder.Build(rows, meta, c => c!, day, Utc, accountFilter: new HashSet<string> { "b" });
        Assert.Equal(TimeSpan.FromHours(2).TotalMilliseconds, onlyB.TotalMs);
        var onlyX = HoursReportBuilder.Build(rows, meta, c => c!, day, Utc, projectFilter: "x");
        Assert.Equal(TimeSpan.FromHours(1).TotalMilliseconds, onlyX.TotalMs);
        Assert.Equal(["x", "y"], onlyX.AllProjects);
    }

    [Fact]
    public void PeriodNavigation()
    {
        var m = ReportPeriod.MonthOf(new DateTime(2026, 11, 15));
        Assert.Equal(new DateTime(2026, 12, 1), m.End);
        Assert.Equal(new DateTime(2026, 10, 1), m.Shift(-1).Start);
        var c = ReportPeriod.Custom(new DateTime(2026, 11, 1), new DateTime(2026, 11, 10));
        Assert.Equal(10, c.Days);
        Assert.Equal(new DateTime(2026, 11, 11), c.Shift(1).Start);
    }

    [Fact]
    public void FormatsDuration()
    {
        Assert.Equal("5h 47min", IntervalMath.FormatDuration((long)TimeSpan.FromMinutes(347).TotalMilliseconds));
        Assert.Equal("35min", IntervalMath.FormatDuration((long)TimeSpan.FromMinutes(35).TotalMilliseconds));
    }
}

public class ProjectResolverTests
{
    [Fact]
    public void WorktreePatternCollapsesToRepo() =>
        Assert.Equal("myrepo", ProjectResolver.ResolveWithoutGit(@"C:\code\myrepo\.claude\worktrees\feature-x", new Dictionary<string, string>()));

    [Fact]
    public void LongestKnownPrefixWins()
    {
        var known = new Dictionary<string, string> { [@"C:\code"] = "code", [@"C:\code\big"] = "big" };
        Assert.Equal("big", ProjectResolver.ResolveWithoutGit(@"C:\code\big\src\lib", known));
    }

    [Fact]
    public void FallsBackToBaseName() =>
        Assert.Equal("thing", ProjectResolver.ResolveWithoutGit(@"D:\x\thing\", new Dictionary<string, string>()));

    [Fact]
    public void UsesGitRootWhenAvailable()
    {
        var r = new ProjectResolver(gitRoot: _ => @"C:\repos\main-repo");
        Assert.Equal("main-repo", r.Resolve(@"C:\repos\main-repo-wt\sub"));
    }
}

public class DatabaseTests
{
    [Fact]
    public void MergesImportIntervalsAcrossChunks()
    {
        using var db = new Database(":memory:");
        var file = new TranscriptFileRow(@"C:\t.jsonl", "acc", 10, 1, 10, null);
        db.SaveTranscriptChunk(file, "acc", [new SessionInterval("s1", "c", 0, 100)], [], "s1", "title");
        db.SaveTranscriptChunk(file, "acc", [new SessionInterval("s1", "c", 0, 150), new SessionInterval("s1", "c", 300, 400)], [], "s1", null);
        var rows = db.QueryIntervals(0, 1000);
        Assert.Equal([(0L, 150L), (300L, 400L)], rows.OrderBy(r => r.Start).Select(r => (r.Start, r.End)));
        Assert.Equal("title", db.GetSessions(["s1"])["s1"].Title);
    }

    [Fact]
    public void EventsRecordFirstHookTime()
    {
        using var db = new Database(":memory:");
        var ingest = db.GetIngest("acc");
        db.InsertEvents("acc", [new HookEvent(500, "UserPromptSubmit", "s1"), new HookEvent(200, "PreToolUse", "s1")], ingest with { EventsOffset = 42 });
        Assert.Equal(200, db.GetSessions(["s1"])["s1"].FirstHookTs);
        Assert.Equal(42, db.GetIngest("acc").EventsOffset);
        Assert.Equal(2, db.GetSessionEvents("acc", "s1").Count);
    }
}

public sealed class DatabaseFileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "cm-db-tests", Guid.NewGuid().ToString("N") + ".sqlite");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // second connection to look at what the Database wrote (rowids, schema)
    private List<T> Query<T>(string sql, Func<Microsoft.Data.Sqlite.SqliteDataReader, T> read)
    {
        using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(read(r));
        return list;
    }

    [Fact]
    public void MergeLeavesEarlierIntervalsOfALongSessionUntouched()
    {
        using var db = new Database(_path);
        var file = new TranscriptFileRow(@"C:\t.jsonl", "acc", 10, 1, 10, null);
        var old = Enumerable.Range(0, 50).Select(i => new SessionInterval("s1", "c", i * 20, i * 20 + 10)).ToList();
        db.SaveTranscriptChunk(file, "acc", old, [], "s1", null);
        var before = Query("SELECT rowid,start,\"end\" FROM intervals", r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)));

        // touches the end of (960,970), overlaps (980,990), plus one new range and a null-cwd token row
        List<SessionInterval> added = [new("s1", "c", 970, 975), new("s1", "c", 985, 1005), new("s1", "c", 1500, 1600)];
        db.SaveTranscriptChunk(file, "acc", added, [new TokenUsageRecord("m1", "s1", null, 5, "x", 1, 2, 3, 4)], "s1", null);

        var expected = IntervalMath.Union(old.Concat(added).Select(i => i.Range)); // what re-merging everything gives
        Assert.Equal(expected, db.QueryIntervals(0, 10_000).OrderBy(r => r.Start).Select(r => new TimeRange(r.Start, r.End)));
        var after = Query("SELECT rowid,start,\"end\" FROM intervals", r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)));
        var untouched = before.Where(b => b.Item3 < 970).ToList();
        Assert.Equal(48, untouched.Count);
        Assert.All(untouched, b => Assert.Contains(b, after)); // same rowid: never deleted and reinserted
        Assert.Equal(new TokenTotals(1, 2, 3, 4), db.TokenTotalsBySession(0, 10)["s1"]);
    }

    [Fact]
    public void MigratesToV5WithTheNewIndexes()
    {
        using (new Database(_path))
        {
        }
        Assert.Equal([5L], Query("PRAGMA user_version", r => r.GetInt64(0)));
        var indexes = Query("SELECT name FROM sqlite_master WHERE type='index'", r => r.GetString(0));
        Assert.Contains("ix_usage_samples_ts", indexes);
        Assert.Contains("ix_intervals_end", indexes);
    }
}

public class DatabaseBatchTests
{
    [Fact]
    public void BatchCommitsTogetherAndRollsBackOnError()
    {
        using var db = new Database(":memory:");
        db.Batch(() =>
        {
            db.SetValue("a", "1");
            db.Batch(() => db.SetValue("b", "2")); // nested: joins the outer transaction
        });
        Assert.Equal(("1", "2"), (db.GetValue("a"), db.GetValue("b")));

        Assert.Throws<InvalidOperationException>(() => db.Batch(() =>
        {
            db.SetValue("a", "changed");
            db.SaveSheetSync(new SheetSyncState(1, "r1", "h", 0, null));
            throw new InvalidOperationException("boom");
        }));
        Assert.Equal("1", db.GetValue("a"));
        Assert.Empty(db.LoadSheetSync());

        db.SetValue("c", "3"); // the connection is usable again
        Assert.Equal("3", db.GetValue("c"));
    }

    [Fact]
    public void NotesBatchRaisesOnceAndOnlyWhenSomethingChanged()
    {
        using var db = new Database(":memory:");
        var store = new ClaudeMonitoring.Core.Notes.NotesStore(db);
        var sources = new List<object?>();
        store.Changed += sources.Add;
        var tag = new object();

        store.Batch(() =>
        {
            for (var i = 0; i < 3; i++) store.Save(new ClaudeMonitoring.Core.Notes.NoteLine { Date = "2026-12-01", Text = "n" + i, Live = false });
        }, tag);
        store.Batch(() => { }, tag);

        Assert.Equal([tag], sources);
        Assert.Equal(3, store.Range(new DateTime(2026, 12, 1), new DateTime(2026, 12, 2)).Count);
    }
}

public sealed class HookIngestTests
{
    private static readonly long T0 = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    [Fact]
    public async Task RunningSessionWithoutNewEventsIsRebuiltOncePerMinute()
    {
        var account = new Accounts.AccountConfig { Id = "acc", Label = "ingest-" + Guid.NewGuid().ToString("N") };
        var path = AppPaths.EventsFileFor(account.Label);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path,
        [
            $$"""{"ts":{{T0}},"event":"UserPromptSubmit","session_id":"s1","cwd":"C:\repo"}""",
            $$"""{"ts":{{T0 + 300_000}},"event":"PostToolUse","session_id":"s1","tool_name":"Bash"}""",
        ]);
        using var db = new Database(":memory:");
        await using var svc = new HoursService(db, () => [account]);
        long End() => db.QueryIntervals(0, long.MaxValue).Single().End;
        try
        {
            Assert.True(svc.IngestAccount(account, T0 + 360_000));
            Assert.Equal(T0 + 360_000, End()); // running: extends to now

            Assert.False(svc.IngestAccount(account, T0 + 370_000)); // 10 s later, no new events: skipped
            Assert.Equal(T0 + 360_000, End());

            Assert.True(svc.IngestAccount(account, T0 + 420_000)); // a minute after the last rebuild
            Assert.Equal(T0 + 420_000, End());

            File.AppendAllText(path, $$"""{"ts":{{T0 + 425_000}},"event":"Stop","session_id":"s1"}""" + "\n");
            Assert.True(svc.IngestAccount(account, T0 + 430_000)); // new events: rebuilt right away
            Assert.Equal(T0 + 425_000, End());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
