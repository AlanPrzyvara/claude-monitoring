using System.Buffers;
using System.Text.Json;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.Core.Hours;

/// <summary>
/// Background hour tracking: incremental transcript import (every 60 s) and hook event ingestion
/// (every 10 s). Builds reports on demand. Events are raised on background threads.
/// </summary>
public sealed class HoursService : IAsyncDisposable
{
    public static readonly TimeSpan TranscriptScanInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan EventsIngestInterval = TimeSpan.FromSeconds(10);
    private const int ReadChunkSize = 1 << 20;

    private readonly Database _db;
    private readonly Func<IReadOnlyList<AccountConfig>> _accounts;
    private readonly ProjectResolver _projects;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private readonly SemaphoreSlim _ingestGate = new(1, 1);
    // running sessions -> when their hook intervals were last rebuilt
    private readonly Dictionary<(string Account, string Session), long> _runningSessions = [];
    private const long IdleRebuildMs = 60_000;
    private Task? _scanLoop;
    private Task? _ingestLoop;
    private bool _firstScanDone;

    public HoursService(Database db, Func<IReadOnlyList<AccountConfig>> accounts)
    {
        _db = db;
        _accounts = accounts;
        _projects = new ProjectResolver(db.LoadProjects());
        _projects.Resolved += (cwd, project) =>
        {
            try
            {
                _db.SaveProject(cwd, project);
            }
            catch (Exception ex)
            {
                Log.Error("save project failed", ex);
            }
        };
    }

    public event Action? DataChanged;
    public event Action<bool>? ImportingChanged;

    public bool IsImporting { get; private set; }

    public Database Database => _db;

    /// <summary>Colour of every known project (defaults + user overrides), "#RRGGBB".</summary>
    public Dictionary<string, string> ProjectColorMap(IEnumerable<string> extraProjects)
    {
        try
        {
            return ProjectColors.Assign(_db.KnownProjectNames().Concat(extraProjects), _db.LoadProjectColors());
        }
        catch (Exception ex)
        {
            Log.Error("project colours failed", ex);
            return ProjectColors.Assign(extraProjects);
        }
    }

    /// <summary>Overrides the colour of a project; null restores the default.</summary>
    public void SetProjectColor(string project, string? color)
    {
        try
        {
            if (color is null || HexColor.Normalize(color) is not { } hex) _db.DeleteProjectColor(project);
            else _db.SetProjectColor(project, hex);
        }
        catch (Exception ex)
        {
            Log.Error("project colour save failed", ex);
        }
    }

    public bool HasCustomProjectColor(string project)
    {
        try
        {
            return _db.LoadProjectColors().ContainsKey(project);
        }
        catch
        {
            return false;
        }
    }

    public void Start()
    {
        _scanLoop ??= Task.Run(() => LoopAsync(TranscriptScanInterval, ScanTranscriptsAsync, _cts.Token));
        _ingestLoop ??= Task.Run(() => LoopAsync(EventsIngestInterval, IngestEventsAsync, _cts.Token));
    }

    private static async Task LoopAsync(TimeSpan interval, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        try
        {
            await work(ct).ConfigureAwait(false);
            using var timer = new PeriodicTimer(interval);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await work(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public Task TriggerScanAsync() => Task.Run(() => ScanTranscriptsAsync(_cts.Token));

    // ---------- transcripts ----------

    private async Task ScanTranscriptsAsync(CancellationToken ct)
    {
        if (!await _scanGate.WaitAsync(0, ct).ConfigureAwait(false)) return;
        var changed = false;
        try
        {
            var known = _db.GetTranscriptFiles();
            var work = new List<(AccountConfig Account, FileInfo File, TranscriptFileRow? Row)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var account in _accounts())
            {
                var dir = account.EffectiveConfigDir;
                if (string.IsNullOrEmpty(dir)) continue;
                foreach (var file in EnumerateTranscripts(dir))
                {
                    if (!seen.Add(file.FullName)) continue; // shared config dir: first account wins
                    known.TryGetValue(file.FullName, out var row);
                    if (row is not null && row.Account != account.Id && _accounts().Any(a => a.Id == row.Account)) continue;
                    var lastWrite = file.LastWriteTimeUtc.Ticks;
                    if (row is not null && row.Length == file.Length && row.LastWrite == lastWrite) continue;
                    work.Add((account, file, row));
                }
            }
            if (work.Count == 0) return;

            var showIndicator = !_firstScanDone || work.Count > 5;
            if (showIndicator) SetImporting(true);
            foreach (var (account, file, row) in work)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    changed |= ImportFile(account, file, row);
                }
                catch (IOException ex)
                {
                    Log.Error($"transcript read failed ({file.Name})", ex);
                }
                catch (Exception ex)
                {
                    Log.Error($"transcript import failed ({file.Name})", ex);
                }
                await Task.Yield();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("transcript scan failed", ex);
        }
        finally
        {
            _firstScanDone = true;
            SetImporting(false);
            _scanGate.Release();
        }
        if (changed) DataChanged?.Invoke();
    }

    internal static IEnumerable<FileInfo> EnumerateTranscripts(string configDir)
    {
        var projects = new DirectoryInfo(Path.Combine(configDir, "projects"));
        if (!projects.Exists) yield break;
        IEnumerable<DirectoryInfo> dirs;
        try
        {
            dirs = projects.EnumerateDirectories().ToList();
        }
        catch
        {
            yield break;
        }
        foreach (var d in dirs)
        {
            List<FileInfo> files;
            try
            {
                // top level only: subagent transcripts live in subfolders and are skipped
                files = d.EnumerateFiles("*.jsonl", SearchOption.TopDirectoryOnly).ToList();
            }
            catch
            {
                continue;
            }
            foreach (var f in files) yield return f;
        }
    }

    private bool ImportFile(AccountConfig account, FileInfo file, TranscriptFileRow? row)
    {
        var offset = row?.Offset ?? 0;
        TranscriptState? state = null;
        if (row?.State is { Length: > 0 } json)
        {
            try
            {
                state = JsonSerializer.Deserialize<TranscriptState>(json);
            }
            catch (JsonException)
            {
                state = null;
            }
        }
        if (file.Length < offset)
        {
            offset = 0; // file was rewritten
            state = null;
        }

        var builder = new TranscriptIntervalBuilder(Path.GetFileNameWithoutExtension(file.Name), state);
        var newOffset = ReadLines(file.FullName, offset, line => builder.ProcessLine(line));
        var intervals = builder.ClosedIntervals.Concat(builder.OpenIntervals()).ToList();
        var updated = new TranscriptFileRow(file.FullName, account.Id, file.Length, file.LastWriteTimeUtc.Ticks, newOffset,
            JsonSerializer.Serialize(builder.State));
        _db.SaveTranscriptChunk(updated, account.Id, intervals, builder.Tokens, builder.SessionId, builder.Title);
        return intervals.Count > 0 || builder.Tokens.Count > 0 || newOffset != offset;
    }

    /// <summary>Reads complete lines from <paramref name="offset"/>; returns the offset after the last complete line.</summary>
    /// <remarks>A line is only valid during the callback: the buffer is reused.</remarks>
    internal static long ReadLines(string path, long offset, Action<ReadOnlyMemory<byte>> onLine)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
        fs.Seek(offset, SeekOrigin.Begin);
        var buffer = ArrayPool<byte>.Shared.Rent(ReadChunkSize);
        try
        {
            var carry = new MemoryStream();
            var consumed = offset;
            int read;
            while ((read = fs.Read(buffer, 0, ReadChunkSize)) > 0)
            {
                var chunk = buffer.AsMemory(0, read);
                while (true)
                {
                    var nl = chunk.Span.IndexOf((byte)'\n');
                    if (nl < 0)
                    {
                        carry.Write(chunk.Span);
                        break;
                    }
                    var piece = chunk[..nl];
                    if (carry.Length > 0)
                    {
                        carry.Write(piece.Span);
                        var full = carry.GetBuffer().AsMemory(0, (int)carry.Length);
                        consumed += full.Length + 1;
                        onLine(TrimCr(full));
                        carry.SetLength(0);
                    }
                    else
                    {
                        consumed += piece.Length + 1;
                        onLine(TrimCr(piece));
                    }
                    chunk = chunk[(nl + 1)..];
                }
            }
            return consumed;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static ReadOnlyMemory<byte> TrimCr(ReadOnlyMemory<byte> s) => s.Length > 0 && s.Span[^1] == (byte)'\r' ? s[..^1] : s;

    private void SetImporting(bool value)
    {
        if (IsImporting == value) return;
        IsImporting = value;
        ImportingChanged?.Invoke(value);
    }

    // ---------- hook events ----------

    private async Task IngestEventsAsync(CancellationToken ct)
    {
        if (!await _ingestGate.WaitAsync(0, ct).ConfigureAwait(false)) return;
        var changed = false;
        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var account in _accounts())
            {
                changed |= IngestAccount(account, now);
            }
        }
        catch (Exception ex)
        {
            Log.Error("event ingest failed", ex);
        }
        finally
        {
            _ingestGate.Release();
        }
        if (changed) DataChanged?.Invoke();
    }

    internal bool IngestAccount(AccountConfig account, long now)
    {
        var path = AppPaths.EventsFileFor(account.Label);
        var affected = new HashSet<string>(StringComparer.Ordinal);
        lock (_runningSessions)
        {
            foreach (var ((a, s), rebuiltAt) in _runningSessions)
            {
                // without new events only the running interval's end moves: once a minute is enough
                if (a == account.Id && now - rebuiltAt >= IdleRebuildMs) affected.Add(s);
            }
        }

        var file = new FileInfo(path);
        if (file.Exists)
        {
            var ingest = _db.GetIngest(account.Id);
            var fileId = file.CreationTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var offset = ingest.EventsFileId == fileId && file.Length >= ingest.EventsOffset ? ingest.EventsOffset : 0;
            if (file.Length > offset)
            {
                var events = new List<HookEvent>();
                var newOffset = ReadLines(path, offset, line =>
                {
                    var e = ParseEventLine(line);
                    if (e is not null) events.Add(e);
                });
                _db.InsertEvents(account.Id, events, ingest with { EventsOffset = newOffset, EventsFileId = fileId });
                foreach (var e in events) affected.Add(e.SessionId);
            }
        }

        foreach (var session in affected)
        {
            var result = HookIntervalBuilder.Build(_db.GetSessionEvents(account.Id, session), now);
            _db.ReplaceHookIntervals(account.Id, session, result.Intervals);
            lock (_runningSessions)
            {
                if (result.IsRunning) _runningSessions[(account.Id, session)] = now;
                else _runningSessions.Remove((account.Id, session));
            }
        }
        return affected.Count > 0;
    }

    internal static HookEvent? ParseEventLine(ReadOnlyMemory<byte> line)
    {
        if (line.IsEmpty) return null;
        try
        {
            using var doc = JsonDocument.Parse(line); // no copy: the document is disposed before the buffer is reused
            var el = doc.RootElement;
            if (el.ValueKind != JsonValueKind.Object) return null;
            string? S(string n) => el.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            long? ts = null;
            if (el.TryGetProperty("ts", out var t))
            {
                if (t.ValueKind == JsonValueKind.Number && t.TryGetInt64(out var ms)) ts = ms;
                else if (t.ValueKind == JsonValueKind.String) ts = Usage.UsageParser.ParseIso(t.GetString())?.ToUnixTimeMilliseconds();
            }
            var ev = S("event");
            var session = S("session_id");
            if (ts is null || string.IsNullOrEmpty(ev) || string.IsNullOrEmpty(session)) return null;
            return new HookEvent(ts.Value, ev, session, S("cwd"), S("transcript_path"), S("tool_name"), S("notification_type"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void MarkHooksInstalled(string accountId, bool installed)
    {
        var row = _db.GetIngest(accountId);
        _db.SaveIngest(row with { HooksInstalledAt = installed ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : null });
    }

    // ---------- reports ----------

    public Task<HoursReport> BuildReportAsync(ReportPeriod period, IReadOnlySet<string>? accountFilter, string? projectFilter) =>
        Task.Run(() =>
        {
            var zone = TimeZoneInfo.Local;
            var from = HoursReportBuilder.ToUtcMs(period.Start, zone);
            var to = HoursReportBuilder.ToUtcMs(period.End, zone);
            var rows = _db.QueryIntervals(from, to);
            var sessions = _db.GetSessions(rows.Select(r => r.SessionId));
            var tokens = _db.TokenTotalsBySession(from, to);
            return HoursReportBuilder.Build(rows, sessions, _projects.Resolve, period, zone, accountFilter, projectFilter, tokens);
        });

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            if (_scanLoop is not null) await _scanLoop.ConfigureAwait(false);
            if (_ingestLoop is not null) await _ingestLoop.ConfigureAwait(false);
        }
        catch
        {
            // shutting down
        }
        _cts.Dispose();
    }
}
