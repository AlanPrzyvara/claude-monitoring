using System.Globalization;
using System.Net;
using System.Text;
using ClaudeMonitoring.Core.Usage;

namespace ClaudeMonitoring.App.Services;

/// <summary>
/// Development aid (CLAUDE_MONITORING_DEMO=1): answers usage requests locally with sample numbers so the UI
/// can be exercised without network access or real credentials. Usage rises with time inside each window
/// (session ~22%/h, week 8..23%/day depending on the token) so the forecasts have something to show, and
/// <see cref="Backfill"/> invents the history that would have led to the first reading.
/// </summary>
internal sealed class DemoUsageHandler : HttpMessageHandler
{
    public static bool Enabled => Environment.GetEnvironmentVariable("CLAUDE_MONITORING_DEMO") == "1";

    private static readonly TimeSpan SessionLength = TimeSpan.FromHours(5);
    private static readonly TimeSpan WeekLength = TimeSpan.FromDays(7);
    private const double SessionRatePerHour = 22;
    private const double WeeklyBase = 5;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = request.Headers.Authorization?.Parameter ?? "";
        var seed = token.Sum(c => (int)c) % 60; // stable per token, unlike string.GetHashCode
        var now = DateTimeOffset.UtcNow;
        var sessionReset = NextBoundary(now, SessionLength, TimeSpan.FromMinutes(seed));
        var weeklyReset = NextBoundary(now, WeekLength, TimeSpan.FromHours(seed));
        var sessionElapsed = (now - (sessionReset - SessionLength)).TotalHours;
        var weekElapsed = (now - (weeklyReset - WeekLength)).TotalDays;
        var session = Math.Min(100, seed % 15 + SessionRatePerHour * sessionElapsed);
        var weekly = Math.Min(100, WeeklyBase + (8 + seed / 4.0) * weekElapsed);
        var json = $$$"""
            {"five_hour":{"utilization":{{{F(session)}}},"resets_at":"{{{sessionReset:yyyy-MM-ddTHH:mm:ss.ffffffzzz}}}"},
             "seven_day":{"utilization":{{{F(weekly)}}},"resets_at":"{{{weeklyReset:yyyy-MM-ddTHH:mm:ssZ}}}"}}
            """;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
    }

    private static string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);

    private static DateTimeOffset NextBoundary(DateTimeOffset now, TimeSpan length, TimeSpan offset)
    {
        var ticks = now.UtcTicks - offset.Ticks;
        var next = (ticks / length.Ticks + 1) * length.Ticks + offset.Ticks;
        return new DateTimeOffset(next, TimeSpan.Zero);
    }

    /// <summary>
    /// Invented past readings consistent with the demo curves and the <paramref name="current"/> reading:
    /// the last hour every 150 s (session + week) and hourly weekly readings for the previous 8 weeks.
    /// </summary>
    public static List<(DateTimeOffset At, UsageData Data)> Backfill(UsageData current, DateTimeOffset now)
    {
        var list = new List<(DateTimeOffset, UsageData)>();
        if (current.Weekly is not { Utilization: { } wNow, ResetsAt: { } wReset }) return list;
        var weekStart = wReset - WeekLength;
        var weekRate = Math.Max(1, (wNow - WeeklyBase) / Math.Max(0.05, (now - weekStart).TotalDays));

        (double Pct, DateTimeOffset Reset) WeeklyAt(DateTimeOffset t)
        {
            var k = 0; // windows back from the current one
            var start = weekStart;
            while (t < start)
            {
                start -= WeekLength;
                k++;
            }
            var factor = k == 0 ? 1 : 0.45 + 0.15 * (k % 4); // vary the past peaks
            return (Math.Min(100, (WeeklyBase + weekRate * (t - start).TotalDays) * factor), start + WeekLength);
        }

        UsageWindow Week(DateTimeOffset t)
        {
            var (pct, reset) = WeeklyAt(t);
            return new UsageWindow(pct, reset);
        }

        for (var t = now.AddDays(-56); t < now.AddHours(-1); t = t.AddHours(1))
        {
            list.Add((t, new UsageData(null, Week(t))));
        }
        var session = current.Session;
        for (var t = now.AddMinutes(-60); t < now.AddSeconds(-60); t = t.AddSeconds(150))
        {
            UsageWindow? s = null;
            if (session is { Utilization: { } sNow, ResetsAt: { } sReset } && t >= sReset - SessionLength)
            {
                s = new UsageWindow(Math.Max(0, sNow - SessionRatePerHour * (now - t).TotalHours), sReset);
            }
            list.Add((t, new UsageData(s, Week(t))));
        }
        return list;
    }
}
