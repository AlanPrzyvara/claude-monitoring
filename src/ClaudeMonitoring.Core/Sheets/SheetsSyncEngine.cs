using System.Security.Cryptography;
using System.Text;
using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Sheets;

public sealed record SheetsSyncResult(
    int Pushed, int Pulled, int CreatedRemote, int CreatedLocal, int DeletedRemote, int DeletedLocal,
    int Conflicts, int Pending, string? MostRecentTab, string? Warning, bool More = false)
{
    // More: the script ran out of time (big first import); sync again right away to continue
    public int Changes => Pushed + Pulled + CreatedRemote + CreatedLocal + DeletedRemote + DeletedLocal;
}

/// <summary>
/// Two-way sync between note entries and spreadsheet rows, as a three-way merge per row (app now / sheet now /
/// content at the last sync):
/// <list type="bullet">
/// <item>only the app changed → push; only the sheet changed → pull; both changed → the sheet wins (conflict);</item>
/// <item>new on one side → created on the other (first link matches existing rows by date + text + type);</item>
/// <item>deleted on one side and unchanged on the other → deleted there; deleted but changed on the other → recreated.</item>
/// </list>
/// Nothing in the app changes unless the remote batch succeeded, so a failed sync can simply be retried.
/// Notes dated before <see cref="SheetsSettings.StartDate"/> and tabs of earlier months are never touched; new
/// rows always go to the most recent month tab.
/// </summary>
public sealed class SheetsSyncEngine(NotesStore store, ISheetsRemote remote, Func<SheetsSettings> settings)
{
    private readonly Database _db = store.Database;

    /// <summary>Default project of the most recent tab seen by the last sync (for the pending estimate).</summary>
    public string LastDefaultProject { get; private set; } = "";

    // ---------- mapping ----------
    // After taking a row from the sheet the stored hash is the sheet's: if the app reads it differently (a weekend extra by
    // its date) that difference is a local change and is pushed back once.

    public static string TypeOf(ExtraType t) => t switch
    {
        ExtraType.Extra => SheetRowTypes.Extra,
        ExtraType.ExtraNoturno => SheetRowTypes.ExtraNoturno,
        ExtraType.ExtraFds => SheetRowTypes.ExtraFds,
        ExtraType.ExtraNoturnoFds => SheetRowTypes.ExtraNoturnoFds,
        _ => SheetRowTypes.Normal,
    };

    public static ExtraType ExtraOf(string type) => type switch
    {
        SheetRowTypes.Extra => ExtraType.Extra,
        SheetRowTypes.ExtraNoturno => ExtraType.ExtraNoturno,
        SheetRowTypes.ExtraFds => ExtraType.ExtraFds,
        SheetRowTypes.ExtraNoturnoFds => ExtraType.ExtraNoturnoFds,
        _ => ExtraType.Normal,
    };

    private static string NormText(string text) => NotesLogic.DisplayText(text.Replace("\r\n", "\n")).Trim();

    public static string Hash(string date, string project, string text, string type, int? minutes)
    {
        var s = string.Join('\u001f', date, project.Trim(), NormText(text), type, minutes?.ToString() ?? "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..20];
    }

    public static string HashApp(NoteLine e, string defaultProject) =>
        Hash(e.Date, string.IsNullOrWhiteSpace(e.Group) ? defaultProject : e.Group!, e.Text, TypeOf(e.Extra), e.DurationMinutes);

    public static string HashRemote(SheetRow r, string defaultProject) =>
        Hash(r.Date, string.IsNullOrWhiteSpace(r.Project) ? defaultProject : r.Project, r.Text, r.Type, r.DurationMinutes);

    // the type as it applies on the day the task was done, so a red "extra" row on a Saturday (or sent to the next
    // month with a Saturday "dd/mm/aaaa" in front) still matches the app's weekend extra
    private static string MatchKey(string date, string text, string type) =>
        $"{date}|{NormText(text).ToLowerInvariant()}|{TypeOf(NoteSheet.ForDate(ExtraOf(type), NotesLogic.RealDay(text) ?? date))}";

    private bool InScope(NoteLine e, string startKey, bool linked) =>
        !string.IsNullOrWhiteSpace(e.Text) && string.CompareOrdinal(e.Date, startKey) >= 0 && (linked || e.Kind != NoteLineKind.Group);

    /// <summary>
    /// Local estimate of app changes not yet in the sheet: new or changed entries, plus linked entries deleted in
    /// the app (their row is still in the sheet). Works offline: it only reads the local database.
    /// </summary>
    public int CountPending()
    {
        var s = settings();
        var startKey = NotesLogic.DayKey(s.Start);
        var states = _db.LoadSheetSync().ToDictionary(x => x.EntryId);
        var entries = store.Range(s.Start, s.Start.AddYears(100));
        var present = entries.Select(e => e.Id).ToHashSet();
        var changed = entries.Count(e => InScope(e, startKey, states.ContainsKey(e.Id))
                                         && (!states.TryGetValue(e.Id, out var st) || st.LastHash != HashApp(e, LastDefaultProject)));
        // linked but gone from the range: deleted in the app (an entry moved before the start date is only unlinked)
        var deleted = states.Keys.Count(id => !present.Contains(id) && _db.LoadNoteEntry(id) is null);
        return changed + deleted;
    }

    // ---------- sync ----------

    public async Task<SheetsSyncResult> SyncAsync(CancellationToken ct = default)
    {
        var s = settings();
        var start = s.Start.Date;
        var startKey = NotesLogic.DayKey(start);
        var pattern = new TabNamePattern(s.TabPattern);

        // The tab list is kept between syncs: "list" answers the current tab names anyway, so a sync with nothing to
        // send is a single call to Google (each call costs seconds through the Apps Script redirect).
        var info = _tabs is not null && DateTime.UtcNow - _tabsAt < TabsMaxAge ? _tabs : await remote.InfoAsync(light: true, ct);
        var (scope, target) = SelectTabs(pattern, info.Tabs, start);
        var list = scope.Count == 0 ? new SheetsList() : await remote.ListAsync(scope.Select(t => t.Name).ToList(), target?.Name, ct);
        if (list.Tabs is { Count: > 0 } current && !SameTabs(current, info.Tabs))
        {
            // tabs changed since the last sync (e.g. a new month tab): select again and read the right tabs
            info = new SheetsInfo { Tabs = current };
            var (scope2, target2) = SelectTabs(pattern, current, start);
            if (!SameTabs(scope2, scope) || target2?.Name != target?.Name)
            {
                list = scope2.Count == 0 ? new SheetsList() : await remote.ListAsync(scope2.Select(t => t.Name).ToList(), target2?.Name, ct);
            }
            (scope, target) = (scope2, target2);
        }
        _tabs = info;
        _tabsAt = DateTime.UtcNow;
        string? warning = target is null ? $"Crie a aba \"{pattern.Format(start.Year, start.Month)}\" (ou a do mês atual) na planilha." : null;
        // details of the target come with "list" (new script) or with a full "info" (older script)
        var defaultProject = list.Target?.DefaultProject ?? target?.DefaultProject ?? "";
        LastDefaultProject = defaultProject;

        var rows = list.Rows;
        // An incomplete list leaves out rows that are not tagged yet: one of them could be the twin of a new app
        // note, so creating rows in the sheet waits until the list is complete (avoids duplicates).
        var deferCreates = list.More;
        var scopeTabs = scope.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var remoteById = rows.Where(r => r.Id.Length > 0).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());

        var states = _db.LoadSheetSync();
        var linkedEntries = states.Select(x => x.EntryId).ToHashSet();
        var entries = store.Range(start, start.AddYears(100)).Where(e => InScope(e, startKey, linkedEntries.Contains(e.Id))).ToDictionary(e => e.Id);

        var ops = new List<SheetOp>();
        var afterSuccess = new List<Action<Dictionary<string, SheetOpResult>>>();
        int pushed = 0, pulled = 0, createdRemote = 0, createdLocal = 0, deletedRemote = 0, deletedLocal = 0, conflicts = 0, pending = 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var usedRemote = new HashSet<string>();

        SheetOp UpsertOp(NoteLine e, string? id, string? tab) => new()
        {
            Op = "upsert",
            Ref = e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Id = id,
            Tab = tab,
            Date = e.Date,
            Project = string.IsNullOrWhiteSpace(e.Group) ? defaultProject : e.Group,
            Text = NotesLogic.DisplayText(e.Text),
            Type = TypeOf(e.Extra),
            DurationMinutes = e.DurationMinutes,
        };

        void Pull(NoteLine e, SheetRow r)
        {
            e.Date = r.Date;
            e.Group = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project;
            var text = r.Text.Replace("\r\n", "\n");
            e.Text = e.Kind == NoteLineKind.Note && !text.TrimStart().StartsWith('-') ? "- " + text : text;
            e.DurationMinutes = r.DurationMinutes;
            e.Extra = ExtraOf(r.Type);
            store.Save(e, this);
        }

        // 1) linked pairs
        foreach (var st in states)
        {
            entries.TryGetValue(st.EntryId, out var a);
            remoteById.TryGetValue(st.RemoteId, out var r);
            if (r is not null) usedRemote.Add(r.Id);
            var remoteOutOfScope = r is null && st.Tab is not null && !scopeTabs.Contains(st.Tab);
            var appOutOfScope = a is null && _db.LoadNoteEntry(st.EntryId) is not null; // exists but moved before the start date
            if (remoteOutOfScope || appOutOfScope)
            {
                _db.DeleteSheetSync(st.EntryId); // unlink only, never delete outside the scope
                continue;
            }
            if (a is null && r is null)
            {
                _db.DeleteSheetSync(st.EntryId);
                continue;
            }
            if (a is null)
            {
                var hr = HashRemote(r!, defaultProject);
                if (hr == st.LastHash)
                {
                    var op = new SheetOp { Op = "delete", Id = r!.Id, Tab = r.Tab, Ref = st.EntryId.ToString(System.Globalization.CultureInfo.InvariantCulture) };
                    ops.Add(op);
                    deletedRemote++;
                    afterSuccess.Add(res => { if (Done(res, op)) _db.DeleteSheetSync(st.EntryId); });
                }
                else
                {
                    // deleted in the app but edited in the sheet: the sheet wins → recreate in the app
                    var row = r!;
                    afterSuccess.Add(_ =>
                    {
                        _db.DeleteSheetSync(st.EntryId);
                        var e = NewEntry(row);
                        store.Save(e, this);
                        _db.SaveSheetSync(new SheetSyncState(e.Id, row.Id, HashRemote(row, defaultProject), now, row.Tab));
                    });
                    createdLocal++;
                    conflicts++;
                }
                continue;
            }
            var ha = HashApp(a, defaultProject);
            if (r is null)
            {
                if (ha == st.LastHash)
                {
                    var e = a;
                    afterSuccess.Add(_ =>
                    {
                        store.Delete(e, this);
                        _db.DeleteSheetSync(st.EntryId);
                    });
                    deletedLocal++;
                }
                else if (target is not null)
                {
                    // deleted in the sheet but edited in the app: recreate the row
                    ops.Add(UpsertOp(a, null, target.Name));
                    var e = a;
                    afterSuccess.Add(res => Link(res, e, ha, defaultProject, now));
                    createdRemote++;
                }
                else
                {
                    pending++;
                }
                continue;
            }
            var hrLinked = HashRemote(r, defaultProject);
            if (ha == hrLinked)
            {
                if (st.LastHash != ha || st.Tab != r.Tab) afterSuccess.Add(_ => _db.SaveSheetSync(st with { LastHash = ha, LastSyncedAt = now, Tab = r.Tab }));
                continue;
            }
            var appChanged = ha != st.LastHash;
            var sheetChanged = hrLinked != st.LastHash;
            if (appChanged && !sheetChanged)
            {
                var op = UpsertOp(a, r.Id, r.Tab);
                ops.Add(op);
                pushed++;
                // only once the sheet really has it (a failed or unprocessed op is sent again next time)
                afterSuccess.Add(res => { if (Done(res, op)) _db.SaveSheetSync(st with { LastHash = ha, LastSyncedAt = now, Tab = r.Tab }); });
            }
            else
            {
                if (appChanged) conflicts++; // both changed: the sheet wins
                var (e, row) = (a, r);
                afterSuccess.Add(_ =>
                {
                    Pull(e, row);
                    _db.SaveSheetSync(st with { LastHash = HashRemote(row, defaultProject), LastSyncedAt = now, Tab = row.Tab });
                });
                pulled++;
            }
        }

        // 2) first link: match unlinked rows and entries by date + text + type
        var linkedRemote = states.Select(x => x.RemoteId).ToHashSet();
        // rows dated before the start date are never imported
        var unlinkedRemote = remoteById.Values
            .Where(r => !usedRemote.Contains(r.Id) && !linkedRemote.Contains(r.Id) && string.CompareOrdinal(r.Date, startKey) >= 0)
            .ToList();
        var byKey = unlinkedRemote.GroupBy(r => MatchKey(r.Date, r.Text, r.Type)).ToDictionary(g => g.Key, g => new Queue<SheetRow>(g));
        var matchedRemote = new HashSet<string>();
        foreach (var e in entries.Values.Where(e => !linkedEntries.Contains(e.Id)).OrderBy(e => e.Date).ThenBy(e => e.Order))
        {
            if (byKey.TryGetValue(MatchKey(e.Date, e.Text, TypeOf(e.Extra)), out var q) && q.Count > 0)
            {
                var r = q.Dequeue();
                matchedRemote.Add(r.Id);
                var ha = HashApp(e, defaultProject);
                if (ha == HashRemote(r, defaultProject))
                {
                    afterSuccess.Add(_ => _db.SaveSheetSync(new SheetSyncState(e.Id, r.Id, ha, now, r.Tab)));
                }
                else
                {
                    afterSuccess.Add(_ =>
                    {
                        Pull(e, r);
                        _db.SaveSheetSync(new SheetSyncState(e.Id, r.Id, HashRemote(r, defaultProject), now, r.Tab));
                    });
                    pulled++;
                }
                continue;
            }
            if (target is null || deferCreates)
            {
                pending++;
                continue;
            }
            ops.Add(UpsertOp(e, null, target.Name));
            var entry = e;
            var hash = HashApp(e, defaultProject);
            afterSuccess.Add(res => Link(res, entry, hash, defaultProject, now));
            createdRemote++;
        }

        // 3) rows that only exist in the sheet → new notes in the app
        foreach (var r in unlinkedRemote.Where(r => !matchedRemote.Contains(r.Id)))
        {
            var row = r;
            afterSuccess.Add(_ =>
            {
                var e = NewEntry(row);
                store.Save(e, this);
                _db.SaveSheetSync(new SheetSyncState(e.Id, row.Id, HashRemote(row, defaultProject), now, row.Tab));
            });
            createdLocal++;
        }

        // 4) remote first; the app only changes when the batch succeeded
        var results = new Dictionary<string, SheetOpResult>();
        var more = list.More;
        if (ops.Count > 0)
        {
            var applied = await remote.ApplyAsync(ops, ct);
            foreach (var res in applied.Results)
            {
                if (res.Ref is not null) results[res.Ref] = res;
                if (!res.Ok) Log.Info($"sheets op failed: {res.Error}");
            }
            more |= applied.More;
            pending += ops.Count(o => o.Ref is null || !results.ContainsKey(o.Ref)); // not reached this time
        }
        // one transaction and a single Changed for the whole sync (not one UI reload per row)
        store.Batch(() =>
        {
            foreach (var act in afterSuccess) act(results);
        }, this);
        pending += results.Values.Count(r => !r.Ok);

        if (conflicts > 0) Log.Info($"sheets sync: {conflicts} conflict(s) resolved in favour of the sheet");
        return new SheetsSyncResult(pushed, pulled, createdRemote, createdLocal, deletedRemote, deletedLocal, conflicts, pending, target?.Name, warning, more);
    }

    private static readonly TimeSpan TabsMaxAge = TimeSpan.FromMinutes(30);
    private SheetsInfo? _tabs;
    private DateTime _tabsAt;

    private static (List<SheetTab> Scope, SheetTab? Target) SelectTabs(TabNamePattern pattern, List<SheetTab> tabs, DateTime start)
    {
        var (scope, mostRecent) = pattern.Select(tabs, start);
        SheetTab? target = null;
        if (mostRecent is not null)
        {
            var ym = pattern.Parse(mostRecent.Name);
            if (ym is null && scope.Count == 0)
            {
                // no tab follows the pattern: use the rightmost tab for reading and writing
                scope = [mostRecent];
                target = mostRecent;
            }
            else if (ym is { } v && new DateTime(v.Year, v.Month, 1) >= new DateTime(start.Year, start.Month, 1))
            {
                target = mostRecent;
            }
        }
        return (scope, target);
    }

    private static bool SameTabs(List<SheetTab> a, List<SheetTab> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Name == p.Second.Name && p.First.Index == p.Second.Index);

    private static bool Done(Dictionary<string, SheetOpResult> results, SheetOp op) =>
        op.Ref is not null && results.TryGetValue(op.Ref, out var r) && r.Ok;

    private void Link(Dictionary<string, SheetOpResult> results, NoteLine e, string hash, string defaultProject, long now)
    {
        if (!results.TryGetValue(e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var res) || !res.Ok || string.IsNullOrEmpty(res.Id)) return;
        _db.SaveSheetSync(new SheetSyncState(e.Id, res.Id!, hash, now, res.Tab));
    }

    private static NoteLine NewEntry(SheetRow r) => new()
    {
        Date = r.Date,
        Text = r.Text.Replace("\r\n", "\n"),
        Group = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project,
        DurationMinutes = r.DurationMinutes,
        Extra = ExtraOf(r.Type),
        Live = false,
    };
}
