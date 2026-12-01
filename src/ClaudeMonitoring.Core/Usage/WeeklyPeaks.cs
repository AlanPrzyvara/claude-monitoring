namespace ClaudeMonitoring.Core.Usage;

/// <summary>Highest weekly utilization seen in one weekly window of one account.</summary>
public sealed record WeeklyPeak(string Account, DateTimeOffset ResetsAt, double PeakPct);

/// <summary>One calendar week (Monday..Sunday, local) of the weekly-peak chart, with the peak per account.</summary>
/// <param name="Current">the slot holds a window that has not reset yet</param>
public sealed record WeeklyPeakSlot(DateOnly WeekStart, bool Current, IReadOnlyDictionary<string, double> Peaks)
{
    public DateOnly WeekEnd => WeekStart.AddDays(6);
}

/// <summary>Groups weekly usage samples into "peak per week" for the overview chart.</summary>
public static class WeeklyPeaks
{
    /// <summary>Reset times closer than this are the same window (the API reports them with some jitter).</summary>
    public static readonly TimeSpan SameWindowTolerance = TimeSpan.FromHours(3);

    /// <summary>Merges per-account buckets whose reset times are within <see cref="SameWindowTolerance"/>.</summary>
    public static List<WeeklyPeak> MergeWindows(IEnumerable<WeeklyPeak> buckets)
    {
        var result = new List<WeeklyPeak>();
        foreach (var group in buckets.GroupBy(b => b.Account))
        {
            WeeklyPeak? open = null;
            foreach (var b in group.OrderBy(b => b.ResetsAt))
            {
                if (open is not null && b.ResetsAt - open.ResetsAt <= SameWindowTolerance)
                {
                    open = open with { ResetsAt = b.ResetsAt, PeakPct = Math.Max(open.PeakPct, b.PeakPct) };
                    continue;
                }
                if (open is not null) result.Add(open);
                open = b;
            }
            if (open is not null) result.Add(open);
        }
        return result;
    }

    /// <summary>
    /// The last <paramref name="weeks"/> calendar weeks (oldest first), ending at the week of the newest window
    /// (or the current week). Each window counts in the week it resets (ends) in; empty weeks are kept.
    /// </summary>
    public static List<WeeklyPeakSlot> Slots(IEnumerable<WeeklyPeak> windows, DateTimeOffset now, int weeks = 8, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var list = windows.ToList();
        var nowWeek = WeekStartOf(now, zone);
        var last = list.Count == 0 ? nowWeek : list.Select(w => WeekStartOf(w.ResetsAt, zone)).Append(nowWeek).Max();
        var first = last.AddDays(-7 * (weeks - 1));
        var slots = new List<WeeklyPeakSlot>(weeks);
        for (var i = 0; i < weeks; i++)
        {
            var start = first.AddDays(7 * i);
            var inSlot = list.Where(w => WeekStartOf(w.ResetsAt, zone) == start).ToList();
            var peaks = inSlot.GroupBy(w => w.Account).ToDictionary(g => g.Key, g => g.Max(w => w.PeakPct));
            slots.Add(new WeeklyPeakSlot(start, inSlot.Any(w => w.ResetsAt > now), peaks));
        }
        return slots;
    }

    /// <summary>Monday of the local week containing <paramref name="t"/>.</summary>
    public static DateOnly WeekStartOf(DateTimeOffset t, TimeZoneInfo zone)
    {
        var d = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).DateTime);
        var offset = ((int)d.DayOfWeek + 6) % 7; // Monday = 0
        return d.AddDays(-offset);
    }
}
