namespace ClaudeMonitoring.Core.Notes;

/// <summary>Claude Code time of a day compared with the durations noted for that day (minutes).</summary>
public sealed record NoteHoursBalance(int ClaudeMinutes, int AnnotatedMinutes)
{
    /// <summary>Claude Code time not covered by notes yet (never negative).</summary>
    public int UnannotatedMinutes => Math.Max(0, ClaudeMinutes - AnnotatedMinutes);
}

/// <summary>Hours tracked from Claude Code ↔ note durations.</summary>
public static class NoteHours
{
    /// <summary>Below this the quick note does not suggest a duration.</summary>
    public const int MinSuggestionMinutes = 5;

    /// <param name="claudeMs">Claude Code time of the day (all projects), in milliseconds</param>
    /// <param name="notesOfDay">entries of that day (group titles and empty lines are ignored)</param>
    public static NoteHoursBalance Balance(long claudeMs, IEnumerable<NoteLine> notesOfDay)
    {
        var claude = (int)Math.Round(Math.Max(0, claudeMs) / 60_000.0, MidpointRounding.AwayFromZero);
        var noted = NoteSheet.Totals(NoteSheet.Rows(notesOfDay)).TotalMinutes;
        return new NoteHoursBalance(claude, noted);
    }

    /// <summary>Duration to suggest in the quick note: the unannotated time, when it is at least 5 min.</summary>
    public static int? Suggestion(NoteHoursBalance balance) =>
        balance.UnannotatedMinutes >= MinSuggestionMinutes ? balance.UnannotatedMinutes : null;

    /// <summary>"Claude Code neste dia: 6h30 · anotado: 4h00 · sem anotação: 2h30"; null without Claude Code time.</summary>
    public static string? DayLine(NoteHoursBalance balance) =>
        balance.ClaudeMinutes <= 0
            ? null
            : $"Claude Code neste dia: {Short(balance.ClaudeMinutes)} · anotado: {Short(balance.AnnotatedMinutes)} · sem anotação: {Short(balance.UnannotatedMinutes)}";

    /// <summary>390 → "6h30", 0 → "0h00".</summary>
    public static string Short(int minutes)
    {
        var m = Math.Max(0, minutes);
        return $"{m / 60}h{m % 60:00}";
    }
}
