namespace ClaudeMonitoring.Core.Usage;

/// <summary>One recorded reading of a usage window (utilization in percent, 0..100+).</summary>
public sealed record UsagePoint(DateTimeOffset At, double Percent, DateTimeOffset? ResetsAt);

/// <summary>Tuning for <see cref="UsageForecast.TimeToFull"/>.</summary>
/// <param name="Lookback">only samples newer than now - lookback are fitted</param>
/// <param name="MinPoints">minimum samples (including the current reading) for a fit</param>
/// <param name="MinSpan">minimum time between the oldest and newest fitted sample</param>
public sealed record ForecastOptions(TimeSpan Lookback, int MinPoints, TimeSpan MinSpan)
{
    /// <summary>5-hour window: last hour of samples (one every 150 s), at least 15 minutes of them.</summary>
    public static ForecastOptions Session { get; } = new(TimeSpan.FromMinutes(60), 4, TimeSpan.FromMinutes(15));

    /// <summary>7-day window: the last day of samples, at least 3 hours of them (smooths out bursts).</summary>
    public static ForecastOptions Weekly { get; } = new(TimeSpan.FromHours(24), 4, TimeSpan.FromHours(3));
}

/// <summary>
/// "At the current pace, when does this window hit 100%?" — a least-squares line over the recent samples of the
/// same usage window, anchored at the current reading. Null when there is not enough data, usage is flat or
/// falling, or 100% would only be reached after the window resets.
/// </summary>
public static class UsageForecast
{
    /// <summary>Samples whose reset time differs by more than this belong to another window.</summary>
    public static readonly TimeSpan SameWindowTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Slower than this (percentage points per hour) counts as flat.</summary>
    public const double MinSlopePerHour = 0.05;

    public static DateTimeOffset? TimeToFull(IEnumerable<UsagePoint> samples, UsageWindow? current, DateTimeOffset now, ForecastOptions options)
    {
        if (current?.Utilization is not { } pct || double.IsNaN(pct) || current.ResetsAt is not { } reset) return null;
        if (pct >= 100 || reset <= now) return null;

        var from = now - options.Lookback;
        var points = samples
            .Where(s => s.At >= from && s.At < now && s.ResetsAt is { } r && (r - reset).Duration() <= SameWindowTolerance && !double.IsNaN(s.Percent))
            .Select(s => (s.At, s.Percent))
            .ToList();
        // the current reading is the newest point (drop a sample recorded for this same fetch)
        points.RemoveAll(p => (now - p.At).Duration() < TimeSpan.FromSeconds(20));
        points.Add((now, pct));
        points.Sort((a, b) => a.At.CompareTo(b.At));

        if (points.Count < options.MinPoints) return null;
        if (points[^1].At - points[0].At < options.MinSpan) return null;
        if (points[^1].Percent <= points[0].Percent) return null; // not rising over the period

        var slope = SlopePerHour(points, now);
        if (slope < MinSlopePerHour) return null;

        var hours = (100 - pct) / slope;
        if (hours > (reset - now).TotalHours) return null;
        return now + TimeSpan.FromHours(hours);
    }

    /// <summary>Least-squares slope in percentage points per hour.</summary>
    private static double SlopePerHour(List<(DateTimeOffset At, double Percent)> points, DateTimeOffset origin)
    {
        double n = points.Count, sx = 0, sy = 0, sxx = 0, sxy = 0;
        foreach (var (at, y) in points)
        {
            var x = (at - origin).TotalHours;
            sx += x;
            sy += y;
            sxx += x * x;
            sxy += x * y;
        }
        var den = n * sxx - sx * sx;
        return Math.Abs(den) < 1e-12 ? 0 : (n * sxy - sx * sy) / den;
    }

    /// <summary>"100% às 15:40" (session; local time).</summary>
    public static string SessionCaption(DateTimeOffset fullAt, TimeZoneInfo? zone = null) =>
        "100% às " + TimeZoneInfo.ConvertTime(fullAt, zone ?? TimeZoneInfo.Local).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"100% sex 18:00" (week; local time).</summary>
    public static string WeeklyCaption(DateTimeOffset fullAt, TimeZoneInfo? zone = null) =>
        "100% " + UsageMath.WeekdayTime(fullAt, zone);
}
