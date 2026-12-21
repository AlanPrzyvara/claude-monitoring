using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Sheets;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Tests;

public class TabNamePatternTests
{
    private static readonly TabNamePattern P = new("MMMyy");

    [Theory]
    [InlineData("Nov26", 2026, 11)]
    [InlineData("Dez26", 2026, 12)]
    [InlineData("Jan27", 2027, 1)]
    [InlineData("Fev27", 2027, 2)]
    [InlineData("dez26", 2026, 12)]
    public void ParsesMonthTabs(string name, int year, int month) => Assert.Equal((year, month), P.Parse(name));

    [Theory]
    [InlineData("Resumo")]
    [InlineData("Dez2026")]
    [InlineData("Xyz26")]
    public void IgnoresOtherTabs(string name) => Assert.Null(P.Parse(name));

    [Fact]
    public void FormatsAndCustomPatterns()
    {
        Assert.Equal("Dez26", P.Format(2026, 12));
        var custom = new TabNamePattern("MM-yyyy");
        Assert.Equal((2027, 3), custom.Parse("03-2027"));
        Assert.Equal("03-2027", custom.Format(2027, 3));
        Assert.False(new TabNamePattern("Planilha").IsValid);
    }

    [Fact]
    public void SelectsTabsFromStartMonthAndMostRecent()
    {
        var tabs = new List<SheetTab>
        {
            new() { Name = "Nov26", Index = 0 }, new() { Name = "Jan27", Index = 1 }, new() { Name = "Dez26", Index = 2 }, new() { Name = "Resumo", Index = 3 },
        };
        var (scope, recent) = P.Select(tabs, new DateTime(2026, 12, 1));
        Assert.Equal(["Dez26", "Jan27"], scope.Select(t => t.Name));
        Assert.Equal("Jan27", recent!.Name); // latest month, not the rightmost tab
    }

    [Fact]
    public void FallsBackToRightmostTab()
    {
        var (scope, recent) = P.Select([new() { Name = "A", Index = 0 }, new() { Name = "B", Index = 1 }], new DateTime(2026, 12, 1));
        Assert.Empty(scope);
        Assert.Equal("B", recent!.Name);
    }

    [Fact]
    public void SettingsNormalize()
    {
        var s = new SheetsSettings { StartDate = "x", TabPattern = "abc" };
        s.Normalize();
        Assert.Equal("2026-12-01", s.StartDate);
        Assert.Equal("MMMyy", s.TabPattern);
        Assert.Equal(new DateTime(2026, 12, 1), s.Start);
    }
}

/// <summary>In-memory spreadsheet with the same semantics the Apps Script exposes (ids per row, upsert/delete).</summary>
internal sealed class FakeSheet : ISheetsRemote
{
    private int _next;
    public List<SheetTab> Tabs { get; } = [new() { Name = "Nov26", Index = 0, HeaderOk = true, DefaultProject = "Projeto X" }, new() { Name = "Dez26", Index = 1, HeaderOk = true, DefaultProject = "Projeto X" }];
    public List<SheetRow> Rows { get; } = [];
    public bool Offline { get; set; }
    public int ApplyCalls { get; private set; }

    public SheetRow Add(string tab, string date, string text, string type = SheetRowTypes.Normal, int? minutes = null, string project = "Projeto X")
    {
        var r = new SheetRow { Id = "r" + ++_next, Tab = tab, Date = date, Text = text, Type = type, DurationMinutes = minutes, Project = project, RowIndex = Rows.Count + 3 };
        Rows.Add(r);
        return r;
    }

    public int InfoCalls { get; private set; }

    public Task<SheetsInfo> InfoAsync(bool light, CancellationToken ct)
    {
        if (Offline) throw new SheetsOfflineException("offline");
        InfoCalls++;
        return Task.FromResult(new SheetsInfo { Tabs = Tabs.ToList() });
    }

    /// <summary>Simulates the script running out of time: untagged rows (Id = "") are left out and More is set.</summary>
    public bool ListIncomplete { get; set; }

    /// <summary>Simulates the script running out of time in apply: only this many ops get a result.</summary>
    public int MaxOpsPerCall { get; set; } = int.MaxValue;

    public Task<SheetsList> ListAsync(IReadOnlyList<string> tabs, string? target, CancellationToken ct) =>
        Offline ? throw new SheetsOfflineException("offline")
            : Task.FromResult(new SheetsList
            {
                Rows = Rows.Where(r => tabs.Contains(r.Tab) && !(ListIncomplete && r.Id.Length == 0)).Select(Clone).ToList(),
                More = ListIncomplete,
                Tabs = Tabs.Select(t => new SheetTab { Name = t.Name, Index = t.Index }).ToList(),
                Target = Tabs.FirstOrDefault(t => t.Name == target),
            });

    public Task<SheetsApplied> ApplyAsync(IReadOnlyList<SheetOp> ops, CancellationToken ct)
    {
        ApplyCalls++;
        if (Offline) throw new SheetsOfflineException("offline");
        var results = new List<SheetOpResult>();
        foreach (var op in ops.Take(MaxOpsPerCall))
        {
            if (op.IsDelete)
            {
                Rows.RemoveAll(r => r.Id == op.Id);
                results.Add(new SheetOpResult { Ref = op.Ref, Id = op.Id });
                continue;
            }
            var row = op.Id is null ? null : Rows.FirstOrDefault(r => r.Id == op.Id);
            if (row is null)
            {
                if (Tabs.All(t => t.Name != op.Tab))
                {
                    results.Add(new SheetOpResult { Ref = op.Ref, Ok = false, Error = "no tab" });
                    continue;
                }
                row = Add(op.Tab!, op.Date!, op.Text!, op.Type!, op.DurationMinutes, string.IsNullOrEmpty(op.Project) ? "Projeto X" : op.Project);
            }
            else
            {
                row.Date = op.Date!;
                row.Text = op.Text!;
                row.Type = op.Type!;
                row.DurationMinutes = op.DurationMinutes;
                if (!string.IsNullOrEmpty(op.Project)) row.Project = op.Project;
            }
            results.Add(new SheetOpResult { Ref = op.Ref, Id = row.Id, Tab = row.Tab, RowIndex = row.RowIndex });
        }
        return Task.FromResult(new SheetsApplied { Results = results, More = ops.Count > MaxOpsPerCall });
    }

    private static SheetRow Clone(SheetRow r) => new()
    {
        Id = r.Id, Tab = r.Tab, RowIndex = r.RowIndex, Date = r.Date, Project = r.Project, Text = r.Text, Type = r.Type, DurationMinutes = r.DurationMinutes,
    };
}

public class SheetsSyncEngineTests
{
    private readonly Database _db = new(":memory:");
    private readonly NotesStore _store;
    private readonly FakeSheet _sheet = new();
    private readonly SheetsSyncEngine _engine;

    public SheetsSyncEngineTests()
    {
        _store = new NotesStore(_db);
        _engine = new SheetsSyncEngine(_store, _sheet, () => new SheetsSettings { Enabled = true, StartDate = "2026-12-01" });
    }

    private NoteLine Note(string date, string text, ExtraType extra = ExtraType.Normal, int? minutes = null, string? group = null)
    {
        var l = new NoteLine { Date = date, Text = text, Extra = extra, DurationMinutes = minutes, Group = group, Live = false };
        _store.Save(l);
        return l;
    }

    private List<NoteLine> App() => _store.Range(new DateTime(2026, 1, 1), new DateTime(2030, 1, 1));

    private Task<SheetsSyncResult> Sync() => _engine.SyncAsync();

    [Fact]
    public async Task FirstSyncLinksMatchesAndCreatesTheRestOnBothSides()
    {
        Note("2026-12-02", "Deploy", ExtraType.Extra, 90);
        Note("2026-12-03", "Só no app");
        Note("2026-11-20", "Antes do início");
        _sheet.Add("Dez26", "2026-12-02", "Deploy", SheetRowTypes.Extra, 90, "Projeto X");
        _sheet.Add("Dez26", "2026-12-04", "Só na planilha", SheetRowTypes.ExtraNoturno, 30, "Projeto Y");
        _sheet.Add("Nov26", "2026-11-10", "Mês anterior");

        var r = await Sync();

        Assert.Equal(1, r.CreatedRemote);
        Assert.Equal(1, r.CreatedLocal);
        Assert.Equal(4, _sheet.Rows.Count); // 3 existing + "Só no app"
        Assert.Single(_sheet.Rows, x => x.Text == "Deploy"); // matched, not duplicated
        Assert.Single(_sheet.Rows, x => x.Tab == "Nov26"); // nothing written to the previous month
        Assert.Contains(_sheet.Rows, x => x.Text == "Só no app" && x.Tab == "Dez26" && x.Project == "Projeto X");
        Assert.DoesNotContain(_sheet.Rows, x => x.Text == "Antes do início");
        var imported = App().Single(e => e.Text == "Só na planilha");
        Assert.Equal((ExtraType.ExtraNoturno, 30, "Projeto Y", false), (imported.Extra, imported.DurationMinutes, imported.Group, imported.Live));
        Assert.DoesNotContain(App(), e => e.Text == "Mês anterior");

        var again = await Sync();
        Assert.Equal(0, again.Changes);
    }

    [Fact]
    public async Task ARedExtraOnASaturdayIsPushedBackAsWeekendOnceThenSettles()
    {
        _sheet.Add("Dez26", "2026-12-05", "Plantão de sábado", SheetRowTypes.Extra, 60, "Projeto X");
        await Sync();
        Assert.Equal(ExtraType.ExtraFds, App().Single().Extra);
        await Sync();
        Assert.Equal(SheetRowTypes.ExtraFds, _sheet.Rows.Single().Type);
        var again = await Sync();
        Assert.Equal(0, again.Changes);
    }

    [Fact]
    public async Task AWeekendNoteMatchesItsRedTwinInsteadOfDuplicating()
    {
        Note("2026-12-06", "Deploy de domingo", ExtraType.Extra, 60);
        _sheet.Add("Dez26", "2026-12-06", "Deploy de domingo", SheetRowTypes.Extra, 60, "Projeto X");
        await Sync();
        await Sync();
        Assert.Equal(SheetRowTypes.ExtraFds, _sheet.Rows.Single().Type);
        Assert.Single(App());
        Assert.Equal(0, (await Sync()).Changes);
    }

    [Fact]
    public async Task ANoteSentToTheNextMonthMatchesByItsRealDate()
    {
        // moved to Friday 01/01 but done on Sunday 27/12: weekend extra, and the red row still links to it
        Note("2027-01-01", "27/12/2026 Plantão", ExtraType.Extra, 60);
        _sheet.Add("Dez26", "2027-01-01", "27/12/2026 Plantão", SheetRowTypes.Extra, 60, "Projeto X");
        await Sync();
        await Sync();
        Assert.Equal(SheetRowTypes.ExtraFds, _sheet.Rows.Single().Type);
        Assert.Single(App());
        Assert.Equal(0, (await Sync()).Changes);
    }

    [Fact]
    public async Task ASyncRaisesChangedOnceFromTheEngine()
    {
        Note("2026-12-01", "Revisão");
        await Sync();
        _sheet.Rows.Single(x => x.Text == "Revisão").Text = "Revisão final";
        for (var i = 0; i < 5; i++) _sheet.Add("Dez26", $"2026-12-0{i + 2}", $"Linha {i}");
        var sources = new List<object?>();
        _store.Changed += sources.Add;

        var r = await Sync();

        Assert.Equal((1, 5), (r.Pulled, r.CreatedLocal));
        Assert.Equal([_engine], sources); // one UI reload for the whole sync, tagged with the engine
        Assert.Equal(6, App().Count); // every row really stored
        sources.Clear();
        await Sync();
        Assert.Empty(sources); // nothing changed, nothing raised
    }

    [Fact]
    public async Task NewNotesGoToTheMostRecentTab()
    {
        _sheet.Tabs.Add(new SheetTab { Name = "Jan27", Index = 2, DefaultProject = "Projeto X" });
        Note("2026-12-15", "Nota de dezembro");
        await Sync();
        Assert.Equal("Jan27", _sheet.Rows.Single().Tab);
    }

    [Fact]
    public async Task AppChangePushes()
    {
        var n = Note("2026-12-02", "Tarefa", ExtraType.Normal, 30);
        await Sync();
        n.Text = "Tarefa editada";
        n.DurationMinutes = 45;
        _store.Save(n);
        var r = await Sync();
        Assert.Equal(1, r.Pushed);
        Assert.Equal(("Tarefa editada", 45), (_sheet.Rows.Single().Text, _sheet.Rows.Single().DurationMinutes));
    }

    [Fact]
    public async Task SheetChangePulls()
    {
        Note("2026-12-02", "Tarefa");
        await Sync();
        var row = _sheet.Rows.Single();
        row.Text = "Editado na planilha";
        row.Type = SheetRowTypes.Extra;
        row.Project = "Projeto Y";
        var r = await Sync();
        Assert.Equal(1, r.Pulled);
        var e = App().Single();
        Assert.Equal(("Editado na planilha", ExtraType.Extra, "Projeto Y"), (e.Text, e.Extra, e.Group));
    }

    [Fact]
    public async Task BothChangedSheetWins()
    {
        var n = Note("2026-12-02", "Original");
        await Sync();
        n.Text = "Versão do app";
        _store.Save(n);
        _sheet.Rows.Single().Text = "Versão da planilha";
        var r = await Sync();
        Assert.Equal(1, r.Conflicts);
        Assert.Equal("Versão da planilha", App().Single().Text);
        Assert.Equal("Versão da planilha", _sheet.Rows.Single().Text);
        Assert.Equal(0, (await Sync()).Changes);
    }

    [Fact]
    public async Task DeletedInAppDeletesRow()
    {
        var n = Note("2026-12-02", "Apagar");
        await Sync();
        _store.Delete(n);
        var r = await Sync();
        Assert.Equal(1, r.DeletedRemote);
        Assert.Empty(_sheet.Rows);
    }

    [Fact]
    public async Task DeletionWhileOfflineCountsAsPendingUntilSent()
    {
        var n = Note("2026-12-02", "Apagar offline");
        Note("2026-12-03", "Fica");
        await Sync();
        Assert.Equal(0, _engine.CountPending());
        _store.Delete(n);
        _sheet.Offline = true;
        await Assert.ThrowsAsync<SheetsOfflineException>(Sync);
        Assert.Equal(1, _engine.CountPending());
        _sheet.Offline = false;
        var r = await Sync();
        Assert.Equal(1, r.DeletedRemote);
        Assert.Equal(0, _engine.CountPending());
        Assert.Single(_sheet.Rows);
    }

    [Fact]
    public async Task DeletedInSheetDeletesNote()
    {
        Note("2026-12-02", "Apagar");
        await Sync();
        _sheet.Rows.Clear();
        var r = await Sync();
        Assert.Equal(1, r.DeletedLocal);
        Assert.Empty(App());
    }

    [Fact]
    public async Task DeletedInAppButEditedInSheetComesBack()
    {
        var n = Note("2026-12-02", "Nota");
        await Sync();
        _store.Delete(n);
        _sheet.Rows.Single().Text = "Nota editada";
        var r = await Sync();
        Assert.Equal(1, r.CreatedLocal);
        Assert.Equal("Nota editada", App().Single().Text);
        Assert.Single(_sheet.Rows);
    }

    [Fact]
    public async Task DeletedInSheetButEditedInAppIsRecreated()
    {
        var n = Note("2026-12-02", "Nota");
        await Sync();
        _sheet.Rows.Clear();
        n.Text = "Nota editada";
        _store.Save(n);
        var r = await Sync();
        Assert.Equal(1, r.CreatedRemote);
        Assert.Equal("Nota editada", _sheet.Rows.Single().Text);
    }

    [Fact]
    public async Task OfflineKeepsEverythingAndRetriesWithoutDuplicates()
    {
        Note("2026-12-02", "Offline 1");
        _sheet.Offline = true;
        await Assert.ThrowsAsync<SheetsOfflineException>(Sync);
        Assert.Equal(1, _engine.CountPending());
        Assert.Single(App());

        _sheet.Offline = false;
        var r = await Sync();
        Assert.Equal(1, r.CreatedRemote);
        Assert.Equal(0, _engine.CountPending());
        Assert.Single(_sheet.Rows);
    }

    [Fact]
    public async Task FailedBatchDoesNotChangeTheApp()
    {
        Note("2026-12-02", "Local");
        _sheet.Add("Dez26", "2026-12-03", "Remota");
        var real = _sheet.ApplyCalls;
        _sheet.Offline = false;
        // fail exactly at apply time
        var failing = new FailingApply(_sheet);
        var engine = new SheetsSyncEngine(_store, failing, () => new SheetsSettings { StartDate = "2026-12-01" });
        await Assert.ThrowsAsync<SheetsRemoteException>(() => engine.SyncAsync());
        Assert.DoesNotContain(App(), e => e.Text == "Remota");
        Assert.Empty(_db.LoadSheetSync());
        var r = await Sync();
        Assert.Equal((1, 1), (r.CreatedRemote, r.CreatedLocal));
    }

    [Fact]
    public async Task WithoutATabFromTheStartMonthNothingIsWritten()
    {
        _sheet.Tabs.RemoveAll(t => t.Name == "Dez26");
        Note("2026-12-02", "Esperando a aba");
        var r = await Sync();
        Assert.Equal(1, r.Pending);
        Assert.NotNull(r.Warning);
        Assert.Empty(_sheet.Rows);
    }

    [Fact]
    public async Task DefaultProjectDoesNotPingPong()
    {
        var n = Note("2026-12-02", "Sem grupo");
        await Sync();
        Assert.Equal("Projeto X", _sheet.Rows.Single().Project);
        Assert.Null(App().Single().Group);
        Assert.Equal(0, (await Sync()).Changes);
        Assert.Equal(0, _engine.CountPending());
    }

    [Fact]
    public async Task TypesMapBothWays()
    {
        Note("2026-12-02", "Normal");
        Note("2026-12-02", "Extra", ExtraType.Extra, 60);
        Note("2026-12-02", "Noturno", ExtraType.ExtraNoturno, 120);
        Note("2026-12-05", "FDS", ExtraType.Extra, 30); // Saturday: becomes FDS by itself
        Note("2026-12-06", "Noturno FDS", ExtraType.ExtraNoturno, 45);
        await Sync();
        Assert.Equal([SheetRowTypes.Normal, SheetRowTypes.Extra, SheetRowTypes.ExtraNoturno, SheetRowTypes.ExtraFds, SheetRowTypes.ExtraNoturnoFds],
            new[] { "Normal", "Extra", "Noturno", "FDS", "Noturno FDS" }.Select(t => _sheet.Rows.Single(r => r.Text == t).Type));
        foreach (var t in new[] { ExtraType.Normal, ExtraType.Extra, ExtraType.ExtraNoturno, ExtraType.ExtraFds, ExtraType.ExtraNoturnoFds })
            Assert.Equal(t, SheetsSyncEngine.ExtraOf(SheetsSyncEngine.TypeOf(t)));
    }

    [Fact]
    public async Task IncompleteListDefersCreatesSoAnUntaggedTwinIsNotDuplicated()
    {
        Note("2026-12-02", "Deploy");
        var twin = _sheet.Add("Dez26", "2026-12-02", "Deploy");
        var tag = twin.Id;
        twin.Id = ""; // the script has not tagged this row yet
        _sheet.ListIncomplete = true;

        var r = await Sync();

        Assert.True(r.More);
        Assert.Equal(0, r.CreatedRemote);
        Assert.Single(_sheet.Rows); // no duplicate while the list is incomplete
        twin.Id = tag;
        _sheet.ListIncomplete = false;
        var done = await Sync();
        Assert.False(done.More);
        Assert.Single(_sheet.Rows); // linked to the existing row
        Assert.Equal(0, _engine.CountPending());
    }

    [Fact]
    public async Task OpsTheScriptDidNotReachStayPendingAndGoNextTime()
    {
        var a = Note("2026-12-02", "A");
        var b = Note("2026-12-02", "B");
        await Sync();
        a.Text = "A2";
        _store.Save(a);
        b.Text = "B2";
        _store.Save(b);
        _sheet.MaxOpsPerCall = 1;

        var r = await Sync();

        Assert.True(r.More);
        Assert.Equal(1, _sheet.Rows.Count(x => x.Text.EndsWith('2')));
        Assert.Equal(1, _engine.CountPending()); // the second edit is not marked as synced
        _sheet.MaxOpsPerCall = int.MaxValue;
        await Sync();
        Assert.Equal(["A2", "B2"], _sheet.Rows.Select(x => x.Text).Order());
        Assert.Equal(0, _engine.CountPending());
    }
    [Fact]
    public async Task LaterSyncsSkipTheTabListCall()
    {
        Note("2026-12-02", "A");
        await Sync();
        await Sync();
        await Sync();
        Assert.Equal(1, _sheet.InfoCalls); // tab names come back with "list"
    }

    [Fact]
    public async Task ANewMonthTabIsNoticedWithoutAnInfoCall()
    {
        await Sync();
        _sheet.Tabs.Add(new SheetTab { Name = "Jan27", Index = 2, HeaderOk = true, DefaultProject = "Projeto Z" });
        Note("2027-01-05", "Janeiro");

        var r = await Sync();

        Assert.Equal("Jan27", r.MostRecentTab);
        Assert.Contains(_sheet.Rows, x => x.Text == "Janeiro" && x.Tab == "Jan27" && x.Project == "Projeto Z");
        Assert.Equal(1, _sheet.InfoCalls);
    }
    private sealed class FailingApply(FakeSheet inner) : ISheetsRemote
    {
        public Task<SheetsInfo> InfoAsync(bool light, CancellationToken ct) => inner.InfoAsync(light, ct);
        public Task<SheetsList> ListAsync(IReadOnlyList<string> tabs, string? target, CancellationToken ct) => inner.ListAsync(tabs, target, ct);
        public Task<SheetsApplied> ApplyAsync(IReadOnlyList<SheetOp> ops, CancellationToken ct) => throw new SheetsRemoteException("timeout");
    }
}

public class AppsScriptSourceTests
{
    [Fact]
    public void ScriptIsEmbeddedAndTokenIsFilled()
    {
        Assert.Contains(AppsScriptSource.TokenPlaceholder, AppsScriptSource.Template);
        var s = AppsScriptSource.WithToken("abc123");
        Assert.Contains("var TOKEN = 'abc123';", s);
        Assert.Contains("function doPost", s);
    }

    [Theory]
    [InlineData("https://script.google.com/macros/s/AKfy123/exec", true)]
    [InlineData("http://script.google.com/macros/s/AKfy123/exec", false)]
    [InlineData("https://example.com/exec", false)]
    [InlineData("https://script.google.com/macros/s/AKfy123/dev", false)]
    public void ValidatesWebAppUrl(string url, bool ok) => Assert.Equal(ok, AppsScriptRemote.LooksLikeWebAppUrl(url));

    [Fact]
    public void TokensAreRandomAndUrlSafe()
    {
        var a = SheetsSecretStore.NewToken();
        Assert.NotEqual(a, SheetsSecretStore.NewToken());
        Assert.Matches("^[A-Za-z0-9_-]{40,}$", a);
    }

    [Fact]
    public void SecretRoundTripsEncrypted()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cm-sheets-{Guid.NewGuid():N}.bin");
        try
        {
            var store = new SheetsSecretStore(path);
            store.Save(new SheetsSecretStore.Secret("https://script.google.com/macros/s/x/exec", "tok"));
            Assert.DoesNotContain("tok", File.ReadAllText(path));
            Assert.Equal("tok", store.Load().Token);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class AppsScriptRemoteTests
{
    /// <summary>Like Google: the POST answers 302 to another URL that serves the result to a GET.</summary>
    [Fact]
    public async Task FollowsTheRedirectAndParsesJson()
    {
        var port = Random.Shared.Next(42000, 48000);
        var prefix = $"http://localhost:{port}/";
        using var listener = new System.Net.HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();
        string? postedBody = null;
        var server = Task.Run(async () =>
        {
            var post = await listener.GetContextAsync();
            using (var r = new StreamReader(post.Request.InputStream)) postedBody = await r.ReadToEndAsync();
            post.Response.StatusCode = 302;
            post.Response.RedirectLocation = prefix + "echo?user_content_key=x";
            post.Response.Close();
            var get = await listener.GetContextAsync();
            Assert.Equal("GET", get.Request.HttpMethod);
            var json = """{"ok":true,"title":"Horas","tabs":[{"name":"Dez26","index":0,"headerOk":true,"defaultProject":"Projeto X"}]}"""u8.ToArray();
            get.Response.ContentType = "application/json";
            await get.Response.OutputStream.WriteAsync(json);
            get.Response.Close();
        });
        using var http = new HttpClient();
        var remote = new AppsScriptRemote(prefix + "exec", "tok", http);
        var info = await remote.InfoAsync(light: false, CancellationToken.None);
        await server;
        Assert.Equal("Dez26", info.Tabs.Single().Name);
        Assert.Equal("Projeto X", info.Tabs.Single().DefaultProject);
        Assert.Contains("\"token\":\"tok\"", postedBody);
        Assert.Contains("\"action\":\"info\"", postedBody);
    }

    [Fact]
    public async Task UnauthorizedBecomesAFriendlyError()
    {
        var handler = new StubHandler("""{"ok":false,"error":"unauthorized"}""");
        var remote = new AppsScriptRemote("https://script.google.com/macros/s/x/exec", "t", new HttpClient(handler));
        var ex = await Assert.ThrowsAsync<SheetsRemoteException>(() => remote.InfoAsync(light: false, CancellationToken.None));
        Assert.Contains("Token", ex.Message);
    }

    [Theory]
    [InlineData("busy")]
    [InlineData("Tempo limite do bloqueio: outro processo manteve o bloqueio por muito tempo.")]
    public async Task BusyLockMeansTryAgainNotError(string error)
    {
        var body = System.Text.Json.JsonSerializer.Serialize(new { ok = false, error });
        var remote = new AppsScriptRemote("https://script.google.com/macros/s/x/exec", "t", new HttpClient(new StubHandler(body)));
        await Assert.ThrowsAsync<SheetsBusyException>(() => remote.ListAsync(["Dez26"], null, CancellationToken.None));
    }

    [Fact]
    public async Task ReadsTheMoreFlag()
    {
        var remote = new AppsScriptRemote("https://script.google.com/macros/s/x/exec", "t",
            new HttpClient(new StubHandler("""{"ok":true,"rows":[],"more":true}""")));
        Assert.True((await remote.ListAsync(["Dez26"], null, CancellationToken.None)).More);
    }

    [Theory]
    [InlineData("""{"ok":true,"title":"Horas","tabs":[],"fastTagging":true}""", true)]
    [InlineData("""{"ok":true,"title":"Horas","tabs":[]}""", false)] // older script
    public async Task ReadsFastTagging(string body, bool expected)
    {
        var remote = new AppsScriptRemote("https://script.google.com/macros/s/x/exec", "t", new HttpClient(new StubHandler(body)));
        Assert.Equal(expected, (await remote.InfoAsync(light: false, CancellationToken.None)).FastTagging);
    }

    [Fact]
    public async Task HtmlPageMeansWrongDeployment()
    {
        var remote = new AppsScriptRemote("https://script.google.com/macros/s/x/exec", "t", new HttpClient(new StubHandler("<html>login</html>")));
        await Assert.ThrowsAsync<SheetsRemoteException>(() => remote.InfoAsync(light: false, CancellationToken.None));
    }

    [Fact]
    public async Task NetworkFailureIsReportedAsOffline()
    {
        var remote = new AppsScriptRemote("https://script.google.com/macros/s/x/exec", "t", new HttpClient(new ThrowingHandler()));
        await Assert.ThrowsAsync<SheetsOfflineException>(() => remote.InfoAsync(light: false, CancellationToken.None));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("No such host is known.");
    }

    private sealed class StubHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}
