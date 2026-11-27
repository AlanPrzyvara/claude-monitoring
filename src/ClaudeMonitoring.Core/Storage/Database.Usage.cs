namespace ClaudeMonitoring.Core.Storage;

public sealed record UsageSampleRow(string Account, long Ts, double? SessionPct, double? WeeklyPct);

public sealed partial class Database
{
    /// <summary>Usage samples since <paramref name="fromMs"/> (unix ms), ordered by time.</summary>
    public List<UsageSampleRow> LoadUsageSamples(long fromMs) => Locked(c =>
    {
        var list = new List<UsageSampleRow>();
        using var cmd = Cmd(c, "SELECT account,ts,session_pct,weekly_pct FROM usage_samples WHERE ts >= $f ORDER BY ts", null, ("$f", fromMs));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new UsageSampleRow(r.GetString(0), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetDouble(2), r.IsDBNull(3) ? null : r.GetDouble(3)));
        }
        return list;
    });
}
