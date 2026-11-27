namespace ClaudeMonitoring.Core.Hours;

/// <summary>One hook event as written by ClaudeMonitoring.Hook.exe.</summary>
public sealed record HookEvent(
    long Ts, string Event, string SessionId, string? Cwd = null, string? TranscriptPath = null,
    string? ToolName = null, string? NotificationType = null);

public static class HookEventNames
{
    public const string UserPromptSubmit = "UserPromptSubmit";
    public const string PreToolUse = "PreToolUse";
    public const string PostToolUse = "PostToolUse";
    public const string PostToolUseFailure = "PostToolUseFailure";
    public const string Notification = "Notification";
    public const string PermissionRequest = "PermissionRequest";
    public const string Stop = "Stop";
    public const string SubagentStart = "SubagentStart";
    public const string SubagentStop = "SubagentStop";
    public const string SessionStart = "SessionStart";
    public const string SessionEnd = "SessionEnd";

    public static readonly string[] All =
    [
        UserPromptSubmit, PreToolUse, PostToolUse, PostToolUseFailure, Notification, PermissionRequest,
        Stop, SubagentStart, SubagentStop, SessionStart, SessionEnd,
    ];
}

/// <summary>
/// Hook state machine for one session. UserPromptSubmit starts running; Stop closes at the Stop time;
/// SessionEnd or a new prompt without Stop closes at the last activity; permission prompts and
/// AskUserQuestion/ExitPlanMode pause; tool/subagent activity while idle or paused starts a new interval;
/// running with no activity for more than 30 min closes at the last activity.
/// </summary>
public static class HookIntervalBuilder
{
    public static readonly long InactivityLimitMs = (long)TimeSpan.FromMinutes(30).TotalMilliseconds;

    private static readonly HashSet<string> PauseTools = new(StringComparer.Ordinal) { "AskUserQuestion", "ExitPlanMode" };

    private enum State
    {
        Idle,
        Running,
        Paused,
    }

    public sealed record Result(List<SessionInterval> Intervals, bool IsRunning);

    /// <param name="events">Events of a single session (any order; sorted by timestamp here).</param>
    /// <param name="nowMs">Current time; an interval still running is extended to now (if recent).</param>
    public static Result Build(IEnumerable<HookEvent> events, long nowMs)
    {
        var list = events.OrderBy(e => e.Ts).ToList();
        var intervals = new List<SessionInterval>();
        var state = State.Idle;
        long start = 0, last = 0;
        string? cwd = null;
        var session = list.Count > 0 ? list[0].SessionId : "";

        void Close(long end)
        {
            if (end > start) intervals.Add(new SessionInterval(session, cwd, start, end));
            state = State.Idle;
        }

        void Begin(long ts)
        {
            state = State.Running;
            start = ts;
            last = ts;
        }

        foreach (var e in list)
        {
            if (!string.IsNullOrEmpty(e.Cwd)) cwd = e.Cwd;

            if (state == State.Running && e.Ts - last > InactivityLimitMs)
            {
                Close(last);
            }

            switch (e.Event)
            {
                case HookEventNames.UserPromptSubmit:
                    if (state == State.Running) Close(last);
                    Begin(e.Ts);
                    break;

                case HookEventNames.Stop:
                    if (state == State.Running) Close(e.Ts);
                    state = State.Idle;
                    break;

                case HookEventNames.SessionEnd:
                    if (state == State.Running) Close(last);
                    state = State.Idle;
                    break;

                case HookEventNames.PermissionRequest:
                    Pause(e.Ts);
                    break;

                case HookEventNames.Notification:
                    if (e.NotificationType == "permission_prompt") Pause(e.Ts);
                    break;

                case HookEventNames.PreToolUse when e.ToolName is not null && PauseTools.Contains(e.ToolName):
                    Pause(e.Ts);
                    break;

                case HookEventNames.PreToolUse:
                case HookEventNames.PostToolUse:
                case HookEventNames.PostToolUseFailure:
                case HookEventNames.SubagentStart:
                case HookEventNames.SubagentStop:
                    if (state == State.Running) last = Math.Max(last, e.Ts);
                    else Begin(e.Ts);
                    break;
            }
        }

        var running = false;
        if (state == State.Running)
        {
            if (nowMs - last > InactivityLimitMs)
            {
                Close(last);
            }
            else
            {
                var end = Math.Max(last, nowMs);
                if (end > start) intervals.Add(new SessionInterval(session, cwd, start, end));
                running = true;
            }
        }
        return new Result(intervals, running);

        void Pause(long ts)
        {
            if (state == State.Running)
            {
                Close(ts);
                state = State.Paused;
            }
        }
    }
}
