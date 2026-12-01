namespace ClaudeMonitoring.Core.Usage;

/// <summary>Session/week forecast of one account (null = no forecast to show).</summary>
public sealed record UsageForecastResult(DateTimeOffset? SessionFullAt, DateTimeOffset? WeeklyFullAt)
{
    public static UsageForecastResult None { get; } = new(null, null);
}

/// <summary>
/// Recent usage readings per account kept in memory (fed on every fresh fetch, seeded from the database at
/// start) so the forecast does not need a database query on every caption refresh. Thread-safe.
/// </summary>
public sealed class UsageHistory
{
    /// <summary>How long readings are kept (the longest forecast lookback plus some slack).</summary>
    public static readonly TimeSpan Retention = ForecastOptions.Weekly.Lookback + TimeSpan.FromHours(1);

    private readonly object _gate = new();
    private readonly Dictionary<string, List<(DateTimeOffset At, UsagePoint? Session, UsagePoint? Weekly)>> _byAccount = [];

    public void Add(string accountId, DateTimeOffset at, UsageData data) =>
        Add(accountId, at, data.Session?.Utilization, data.Session?.ResetsAt, data.Weekly?.Utilization, data.Weekly?.ResetsAt);

    public void Add(string accountId, DateTimeOffset at, double? sessionPct, DateTimeOffset? sessionReset, double? weeklyPct, DateTimeOffset? weeklyReset)
    {
        var s = sessionPct is { } sp ? new UsagePoint(at, sp, sessionReset) : null;
        var w = weeklyPct is { } wp ? new UsagePoint(at, wp, weeklyReset) : null;
        if (s is null && w is null) return;
        lock (_gate)
        {
            if (!_byAccount.TryGetValue(accountId, out var list)) _byAccount[accountId] = list = [];
            var i = list.Count;
            while (i > 0 && list[i - 1].At > at) i--;
            list.Insert(i, (at, s, w));
            var cutoff = list[^1].At - Retention;
            var drop = 0;
            while (drop < list.Count && list[drop].At < cutoff) drop++;
            if (drop > 0) list.RemoveRange(0, drop);
        }
    }

    public void Remove(string accountId)
    {
        lock (_gate) _byAccount.Remove(accountId);
    }

    public UsageForecastResult Forecast(string accountId, UsageData? current, DateTimeOffset now)
    {
        if (current is null) return UsageForecastResult.None;
        List<UsagePoint> sessions, weeks;
        lock (_gate)
        {
            if (!_byAccount.TryGetValue(accountId, out var list)) return UsageForecastResult.None;
            sessions = list.Where(x => x.Session is not null).Select(x => x.Session!).ToList();
            weeks = list.Where(x => x.Weekly is not null).Select(x => x.Weekly!).ToList();
        }
        return new UsageForecastResult(
            UsageForecast.TimeToFull(sessions, current.Session, now, ForecastOptions.Session),
            UsageForecast.TimeToFull(weeks, current.Weekly, now, ForecastOptions.Weekly));
    }
}
