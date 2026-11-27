namespace ClaudeMonitoring.Core.Usage;

public sealed record RecommendationCandidate(string AccountId, int SessionPercent, int WeeklyPercent, bool Stale);

public static class Recommendation
{
    public const int WeeklyTieThreshold = 5;

    /// <summary>
    /// Picks the account with most room: excludes accounts at/over 100% in either window,
    /// prefers fresh data over stale, lowest weekly wins; if the two best are within 5 points
    /// on weekly, the lower session wins.
    /// </summary>
    public static string? Pick(IEnumerable<RecommendationCandidate> candidates)
    {
        var usable = candidates.Where(c => c.SessionPercent < 100 && c.WeeklyPercent < 100).ToList();
        if (usable.Count == 0) return null;
        var fresh = usable.Where(c => !c.Stale).ToList();
        var pool = fresh.Count > 0 ? fresh : usable;
        var ordered = pool.OrderBy(c => c.WeeklyPercent).ThenBy(c => c.SessionPercent).ToList();
        if (ordered.Count == 1) return ordered[0].AccountId;
        var first = ordered[0];
        var second = ordered[1];
        if (second.WeeklyPercent - first.WeeklyPercent <= WeeklyTieThreshold &&
            second.SessionPercent < first.SessionPercent)
        {
            return second.AccountId;
        }
        return first.AccountId;
    }
}
