namespace ClaudeMonitoring.Core.Hours;

public enum PeriodKind
{
    Day,
    Week,
    Month,
    Custom,
}

/// <summary>Report period in local dates: [Start, End) where End is exclusive (midnight).</summary>
public sealed record ReportPeriod(PeriodKind Kind, DateTime Start, DateTime End)
{
    public static ReportPeriod DayOf(DateTime date) => new(PeriodKind.Day, date.Date, date.Date.AddDays(1));

    /// <summary>Weeks start on Monday.</summary>
    public static ReportPeriod WeekOf(DateTime date)
    {
        var d = date.Date;
        var offset = ((int)d.DayOfWeek + 6) % 7;
        var start = d.AddDays(-offset);
        return new(PeriodKind.Week, start, start.AddDays(7));
    }

    public static ReportPeriod MonthOf(DateTime date)
    {
        var start = new DateTime(date.Year, date.Month, 1);
        return new(PeriodKind.Month, start, start.AddMonths(1));
    }

    public static ReportPeriod Custom(DateTime from, DateTime toInclusive)
    {
        var a = from.Date;
        var b = toInclusive.Date;
        if (b < a) (a, b) = (b, a);
        return new(PeriodKind.Custom, a, b.AddDays(1));
    }

    public static ReportPeriod Of(PeriodKind kind, DateTime date) => kind switch
    {
        PeriodKind.Day => DayOf(date),
        PeriodKind.Week => WeekOf(date),
        PeriodKind.Month => MonthOf(date),
        _ => DayOf(date),
    };

    public ReportPeriod Shift(int direction) => Kind switch
    {
        PeriodKind.Day => DayOf(Start.AddDays(direction)),
        PeriodKind.Week => WeekOf(Start.AddDays(7 * direction)),
        PeriodKind.Month => MonthOf(Start.AddMonths(direction)),
        _ => new(PeriodKind.Custom, Start.AddDays(direction * Days), End.AddDays(direction * Days)),
    };

    public int Days => Math.Max(1, (int)Math.Round((End - Start).TotalDays));

    public bool HourlyBuckets => Kind == PeriodKind.Day;

    public string Title
    {
        get
        {
            var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
            return Kind switch
            {
                PeriodKind.Day => Start.ToString("ddd", pt).TrimEnd('.') + Start.ToString(", dd/MM/yyyy", pt),
                PeriodKind.Week => $"{Start:dd/MM} – {End.AddDays(-1):dd/MM/yyyy}",
                PeriodKind.Month => pt.TextInfo.ToTitleCase(Start.ToString("MMMM yyyy", pt)),
                _ => $"{Start:dd/MM/yyyy} – {End.AddDays(-1):dd/MM/yyyy}",
            };
        }
    }
}

/// <summary>Raw interval row from the database.</summary>
public sealed record IntervalRow(string Account, string SessionId, string? Cwd, long Start, long End, string Source);

public static class IntervalSources
{
    public const string Hook = "hook";
    public const string Import = "import";
}

public sealed record SessionMeta(string SessionId, string? Title, long? FirstHookTs);

public sealed record TokenTotals(long Input, long Output, long CacheRead, long CacheCreation)
{
    public static TokenTotals Zero { get; } = new(0, 0, 0, 0);
    public TokenTotals Add(TokenTotals o) => new(Input + o.Input, Output + o.Output, CacheRead + o.CacheRead, CacheCreation + o.CacheCreation);
    public long Total => Input + Output + CacheRead + CacheCreation;
}

public sealed class HoursBucket
{
    public required DateTime Start { get; init; }
    public required DateTime End { get; init; }
    public long TotalMs { get; set; }
    public Dictionary<string, long> PerAccount { get; } = [];
    public Dictionary<string, long> PerProject { get; } = [];
}

public sealed class SessionSummary
{
    public required string SessionId { get; init; }
    public required string Account { get; init; }
    public string? Title { get; init; }
    public string? Cwd { get; init; }
    public long StartMs { get; init; }
    public long DurationMs { get; init; }
    public List<TimeRange> Ranges { get; init; } = [];
}

public sealed class ProjectSummary
{
    public required string Name { get; init; }
    public long TotalMs { get; set; }
    public Dictionary<string, long> PerAccount { get; } = [];
    public List<SessionSummary> Sessions { get; } = [];
    public TokenTotals Tokens { get; set; } = TokenTotals.Zero;
}

public sealed class HoursReport
{
    public required ReportPeriod Period { get; init; }
    public long TotalMs { get; set; }
    public List<HoursBucket> Buckets { get; } = [];
    public List<ProjectSummary> Projects { get; } = [];
    public Dictionary<string, long> PerAccount { get; } = [];
    public List<string> AllProjects { get; } = [];
    public long AveragePerDayMs => TotalMs / Period.Days;
}

public static class HoursReportBuilder
{
    /// <summary>
    /// Clips intervals to the period, unions overlaps within a session, sums across sessions, buckets them
    /// (hourly for a day, daily otherwise) and groups project → account → session.
    /// Imported (transcript) intervals of a session are only used before that session's first hook event.
    /// </summary>
    public static HoursReport Build(
        IEnumerable<IntervalRow> rows,
        IReadOnlyDictionary<string, SessionMeta> sessions,
        Func<string?, string> projectOf,
        ReportPeriod period,
        TimeZoneInfo? zone = null,
        IReadOnlySet<string>? accountFilter = null,
        string? projectFilter = null,
        IReadOnlyDictionary<string, TokenTotals>? tokensBySession = null)
    {
        zone ??= TimeZoneInfo.Local;
        var from = ToUtcMs(period.Start, zone);
        var to = ToUtcMs(period.End, zone);
        var report = new HoursReport { Period = period };

        // buckets
        var step = period.HourlyBuckets ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1);
        var bucketBounds = new List<(long S, long E)>();
        for (var t = period.Start; t < period.End; t += step)
        {
            report.Buckets.Add(new HoursBucket { Start = t, End = t + step });
            bucketBounds.Add((ToUtcMs(t, zone), ToUtcMs(t + step, zone)));
        }

        var projectSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var bySession = rows.GroupBy(r => (r.Account, r.SessionId));
        var summaries = new List<(SessionSummary S, string Project)>();
        foreach (var group in bySession)
        {
            sessions.TryGetValue(group.Key.SessionId, out var meta);
            var cutoff = meta?.FirstHookTs;
            var ranges = new List<TimeRange>();
            string? cwd = null;
            long cwdWeight = -1;
            foreach (var r in group)
            {
                var range = new TimeRange(r.Start, r.End);
                if (r.Source == IntervalSources.Import && cutoff is { } c)
                {
                    var cut = range.Clip(long.MinValue, c);
                    if (cut is null) continue;
                    range = cut.Value;
                }
                if (r.Cwd is not null && range.DurationMs > cwdWeight)
                {
                    cwd = r.Cwd;
                    cwdWeight = range.DurationMs;
                }
                var clipped = range.Clip(from, to);
                if (clipped is not null) ranges.Add(clipped.Value);
            }
            var project = projectOf(cwd);
            if (ranges.Count == 0) continue;
            projectSet.Add(project);
            if (accountFilter is not null && !accountFilter.Contains(group.Key.Account)) continue;
            if (projectFilter is not null && !string.Equals(project, projectFilter, StringComparison.OrdinalIgnoreCase)) continue;

            var merged = IntervalMath.Union(ranges);
            var total = IntervalMath.TotalMs(merged);
            if (total <= 0) continue;
            summaries.Add((new SessionSummary
            {
                SessionId = group.Key.SessionId,
                Account = group.Key.Account,
                Title = meta?.Title,
                Cwd = cwd,
                StartMs = merged[0].Start,
                DurationMs = total,
                Ranges = merged,
            }, project));
        }
        report.AllProjects.AddRange(projectSet);

        var projects = new Dictionary<string, ProjectSummary>(StringComparer.OrdinalIgnoreCase);
        foreach (var (s, project) in summaries)
        {
            report.TotalMs += s.DurationMs;
            Add(report.PerAccount, s.Account, s.DurationMs);
            if (!projects.TryGetValue(project, out var p))
            {
                p = new ProjectSummary { Name = project };
                projects[project] = p;
            }
            p.TotalMs += s.DurationMs;
            Add(p.PerAccount, s.Account, s.DurationMs);
            p.Sessions.Add(s);
            if (tokensBySession is not null && tokensBySession.TryGetValue(s.SessionId, out var tk)) p.Tokens = p.Tokens.Add(tk);

            foreach (var r in s.Ranges)
            {
                for (var i = 0; i < bucketBounds.Count; i++)
                {
                    var (bs, be) = bucketBounds[i];
                    if (be <= r.Start) continue;
                    if (bs >= r.End) break;
                    var part = r.Clip(bs, be);
                    if (part is null) continue;
                    var b = report.Buckets[i];
                    b.TotalMs += part.Value.DurationMs;
                    Add(b.PerAccount, s.Account, part.Value.DurationMs);
                    Add(b.PerProject, project, part.Value.DurationMs);
                }
            }
        }
        foreach (var p in projects.Values)
        {
            p.Sessions.Sort((a, b) => b.StartMs.CompareTo(a.StartMs));
        }
        report.Projects.AddRange(projects.Values.OrderByDescending(p => p.TotalMs));
        return report;
    }

    private static void Add(Dictionary<string, long> d, string key, long value) =>
        d[key] = d.TryGetValue(key, out var v) ? v + value : value;

    public static long ToUtcMs(DateTime local, TimeZoneInfo zone)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(unspecified)) unspecified = unspecified.AddMinutes(30);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(unspecified, zone), TimeSpan.Zero).ToUnixTimeMilliseconds();
    }
}
