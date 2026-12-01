namespace ClaudeMonitoring.Core.Storage;

public sealed record UsageSampleRow(string Account, long Ts, double? SessionPct, double? WeeklyPct,
    long? SessionResetsAt = null, long? WeeklyResetsAt = null);

public sealed partial class Database
{
    /// <summary>Usage samples since <paramref name="fromMs"/> (unix ms), ordered by time.</summary>
    public List<UsageSampleRow> LoadUsageSamples(long fromMs) => Locked(c =>
    {
        var list = new List<UsageSampleRow>();
        using var cmd = Cmd(c, "SELECT account,ts,session_pct,weekly_pct,session_resets_at,weekly_resets_at FROM usage_samples WHERE ts >= $f ORDER BY ts", null, ("$f", fromMs));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new UsageSampleRow(r.GetString(0), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetDouble(2), r.IsDBNull(3) ? null : r.GetDouble(3),
                r.IsDBNull(4) ? null : r.GetInt64(4), r.IsDBNull(5) ? null : r.GetInt64(5)));
        }
        return list;
    });

    /// <summary>
    /// Peak weekly utilization per account and weekly window since <paramref name="fromMs"/>, the window being
    /// identified by its reset time truncated to the hour (merge near buckets with <see cref="Usage.WeeklyPeaks.MergeWindows"/>).
    /// </summary>
    public List<Usage.WeeklyPeak> LoadWeeklyPeakBuckets(long fromMs) => Locked(c =>
    {
        var list = new List<Usage.WeeklyPeak>();
        using var cmd = Cmd(c, """
            SELECT account, weekly_resets_at / 3600000 AS h, MAX(weekly_pct)
            FROM usage_samples
            WHERE ts >= $f AND weekly_pct IS NOT NULL AND weekly_resets_at IS NOT NULL
            GROUP BY account, h
            """, null, ("$f", fromMs));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Usage.WeeklyPeak(r.GetString(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1) * 3600000), r.GetDouble(2)));
        }
        return list;
    });
}
