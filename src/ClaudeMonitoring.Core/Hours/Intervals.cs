namespace ClaudeMonitoring.Core.Hours;

/// <summary>Half-open time range in unix milliseconds.</summary>
public readonly record struct TimeRange(long Start, long End)
{
    public long DurationMs => Math.Max(0, End - Start);
    public bool IsEmpty => End <= Start;

    public static TimeRange From(DateTimeOffset start, DateTimeOffset end) =>
        new(start.ToUnixTimeMilliseconds(), end.ToUnixTimeMilliseconds());

    public TimeRange? Clip(long from, long to)
    {
        var s = Math.Max(Start, from);
        var e = Math.Min(End, to);
        return e > s ? new TimeRange(s, e) : null;
    }
}

public static class IntervalMath
{
    /// <summary>Merges overlapping/touching ranges; result is sorted and disjoint.</summary>
    public static List<TimeRange> Union(IEnumerable<TimeRange> ranges)
    {
        var sorted = ranges.Where(r => !r.IsEmpty).OrderBy(r => r.Start).ToList();
        var result = new List<TimeRange>(sorted.Count);
        foreach (var r in sorted)
        {
            if (result.Count > 0 && r.Start <= result[^1].End)
            {
                var last = result[^1];
                result[^1] = new TimeRange(last.Start, Math.Max(last.End, r.End));
            }
            else
            {
                result.Add(r);
            }
        }
        return result;
    }

    public static long TotalMs(IEnumerable<TimeRange> ranges) => ranges.Sum(r => r.DurationMs);

    /// <summary>"5h 47min", "35min", "0min".</summary>
    public static string FormatDuration(long ms)
    {
        var totalMinutes = (long)Math.Round(ms / 60000.0);
        var h = totalMinutes / 60;
        var m = totalMinutes % 60;
        return h > 0 ? $"{h}h {m:00}min" : $"{m}min";
    }
}

/// <summary>An activity interval attributed to a session.</summary>
public sealed record SessionInterval(string SessionId, string? Cwd, long Start, long End)
{
    public TimeRange Range => new(Start, End);
}
