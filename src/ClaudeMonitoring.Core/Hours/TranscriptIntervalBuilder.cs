using System.Text.Json;

namespace ClaudeMonitoring.Core.Hours;

/// <summary>Token usage of one assistant message (deduplicated by message id).</summary>
public sealed record TokenUsageRecord(
    string MessageId, string SessionId, string? Cwd, long Ts, string? Model,
    long Input, long Output, long CacheRead, long CacheCreation);

/// <summary>Serializable parser state so a transcript can be read incrementally by byte offset.</summary>
public sealed class TranscriptState
{
    public bool InTurn { get; set; }
    public long SegmentStart { get; set; }
    public long LastTs { get; set; }
    public string? TurnSessionId { get; set; }
    public string? TurnCwd { get; set; }
    public List<TimeRange> PendingSegments { get; set; } = [];
    public TimeRange? TurnDuration { get; set; }
    public string? AiTitle { get; set; }
    public string? CustomTitle { get; set; }
    public string? LastSessionId { get; set; }
    public string? LastCwd { get; set; }
}

/// <summary>
/// Reconstructs active time from a Claude Code transcript (*.jsonl):
/// a turn starts at a real user prompt, extends with every later timestamp and closes at the last
/// activity before the next prompt; gaps longer than 5 min split it. When a
/// <c>system/turn_duration</c> line exists for a turn, [ts - durationMs, ts] is used instead.
/// </summary>
public sealed class TranscriptIntervalBuilder
{
    public static readonly long IdleGapMs = (long)TimeSpan.FromMinutes(5).TotalMilliseconds;

    private readonly string _fallbackSessionId;
    private readonly HashSet<string> _seenUuids = new(StringComparer.Ordinal);
    private readonly List<SessionInterval> _closed = [];
    private readonly List<TokenUsageRecord> _tokens = [];

    public TranscriptIntervalBuilder(string fallbackSessionId, TranscriptState? state = null)
    {
        _fallbackSessionId = fallbackSessionId;
        State = state ?? new TranscriptState();
    }

    public TranscriptState State { get; }

    public IReadOnlyList<SessionInterval> ClosedIntervals => _closed;
    public IReadOnlyList<TokenUsageRecord> Tokens => _tokens;

    public string? Title => !string.IsNullOrWhiteSpace(State.CustomTitle) ? State.CustomTitle : State.AiTitle;

    public string SessionId => State.LastSessionId ?? _fallbackSessionId;

    /// <summary>Processes one JSONL line. Malformed lines are ignored.</summary>
    public void ProcessLine(ReadOnlyMemory<byte> utf8Line)
    {
        if (utf8Line.IsEmpty) return;
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(utf8Line); // no copy: the document is disposed before the line's buffer is reused
        }
        catch (JsonException)
        {
            return;
        }
        using (doc)
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object) Process(doc.RootElement);
        }
    }

    public void ProcessLine(string line) => ProcessLine(System.Text.Encoding.UTF8.GetBytes(line));

    private void Process(JsonElement el)
    {
        var type = GetString(el, "type");
        if (type == "ai-title")
        {
            State.AiTitle = GetString(el, "aiTitle") ?? State.AiTitle;
            return;
        }
        if (type == "custom-title")
        {
            State.CustomTitle = GetString(el, "customTitle") ?? State.CustomTitle;
            return;
        }

        if (GetBool(el, "isSidechain") == true) return;
        var tsText = GetString(el, "timestamp");
        var parsed = Usage.UsageParser.ParseIso(tsText);
        if (parsed is null) return;
        var ts = parsed.Value.ToUnixTimeMilliseconds();

        var uuid = GetString(el, "uuid");
        if (uuid is not null && !_seenUuids.Add(uuid)) return;

        var sessionId = GetString(el, "sessionId");
        if (!string.IsNullOrEmpty(sessionId)) State.LastSessionId = sessionId;
        var cwd = GetString(el, "cwd");
        if (!string.IsNullOrEmpty(cwd)) State.LastCwd = cwd;

        if (type == "assistant") CollectTokens(el, ts);

        if (type == "system" && GetString(el, "subtype") == "turn_duration" &&
            el.TryGetProperty("durationMs", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetDouble(out var durationMs))
        {
            var range = new TimeRange(ts - (long)durationMs, ts);
            if (State.InTurn)
            {
                State.TurnDuration = range;
                State.LastTs = Math.Max(State.LastTs, ts);
            }
            else if (!range.IsEmpty)
            {
                _closed.Add(new SessionInterval(SessionId, State.LastCwd, range.Start, range.End));
            }
            return;
        }

        if (IsRealPrompt(el, type))
        {
            CloseTurn();
            State.InTurn = true;
            State.SegmentStart = ts;
            State.LastTs = ts;
            State.TurnSessionId = SessionId;
            State.TurnCwd = State.LastCwd;
            State.PendingSegments = [];
            State.TurnDuration = null;
            return;
        }

        if (!State.InTurn) return;
        if (ts < State.LastTs) return; // out of order: nothing to extend
        if (ts - State.LastTs > IdleGapMs)
        {
            State.PendingSegments.Add(new TimeRange(State.SegmentStart, State.LastTs));
            State.SegmentStart = ts;
        }
        State.LastTs = ts;
    }

    /// <summary>A real user prompt: type user, has promptId or turnOrigin, no toolUseResult, not meta.</summary>
    internal static bool IsRealPrompt(JsonElement el, string? type)
    {
        if (type != "user") return false;
        if (GetBool(el, "isMeta") == true) return false;
        if (el.TryGetProperty("toolUseResult", out var tur) && tur.ValueKind != JsonValueKind.Null) return false;
        return HasValue(el, "promptId") || HasValue(el, "turnOrigin");
    }

    private void CloseTurn()
    {
        if (!State.InTurn) return;
        var session = State.TurnSessionId ?? SessionId;
        var cwd = State.TurnCwd ?? State.LastCwd;
        foreach (var r in TurnRanges())
        {
            _closed.Add(new SessionInterval(session, cwd, r.Start, r.End));
        }
        State.InTurn = false;
        State.PendingSegments = [];
        State.TurnDuration = null;
    }

    private IEnumerable<TimeRange> TurnRanges()
    {
        if (State.TurnDuration is { IsEmpty: false } td)
        {
            yield return td;
            yield break;
        }
        foreach (var s in State.PendingSegments)
        {
            if (!s.IsEmpty) yield return s;
        }
        var open = new TimeRange(State.SegmentStart, State.LastTs);
        if (!open.IsEmpty) yield return open;
    }

    /// <summary>Intervals of the turn still in progress (provisional; the state is not modified).</summary>
    public IEnumerable<SessionInterval> OpenIntervals()
    {
        if (!State.InTurn) yield break;
        var session = State.TurnSessionId ?? SessionId;
        var cwd = State.TurnCwd ?? State.LastCwd;
        foreach (var r in TurnRanges()) yield return new SessionInterval(session, cwd, r.Start, r.End);
    }

    /// <summary>Closed + provisional intervals: convenient for one-shot parsing.</summary>
    public IReadOnlyList<SessionInterval> AllIntervals() => _closed.Concat(OpenIntervals()).ToList();

    private void CollectTokens(JsonElement el, long ts)
    {
        if (!el.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return;
        var id = GetString(msg, "id");
        if (string.IsNullOrEmpty(id)) return;
        if (!msg.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return;
        _tokens.Add(new TokenUsageRecord(id, SessionId, State.LastCwd, ts, GetString(msg, "model"),
            GetLong(u, "input_tokens"), GetLong(u, "output_tokens"),
            GetLong(u, "cache_read_input_tokens"), GetLong(u, "cache_creation_input_tokens")));
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? GetBool(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        } : null;

    private static long GetLong(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : 0;

    private static bool HasValue(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) &&
        !(v.ValueKind == JsonValueKind.String && string.IsNullOrEmpty(v.GetString()));
}
