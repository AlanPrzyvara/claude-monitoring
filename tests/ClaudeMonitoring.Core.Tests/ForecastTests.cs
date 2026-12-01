using ClaudeMonitoring.Core.Usage;

namespace ClaudeMonitoring.Core.Tests;

public class ForecastTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Reset = Now.AddHours(3);

    /// <summary>Samples every 150 s over the last <paramref name="minutes"/>, at <paramref name="perHour"/> %/h ending at <paramref name="current"/>.</summary>
    private static List<UsagePoint> Ramp(double current, double perHour, int minutes = 60, DateTimeOffset? reset = null)
    {
        var list = new List<UsagePoint>();
        for (var s = minutes * 60; s >= 150; s -= 150)
        {
            var at = Now.AddSeconds(-s);
            list.Add(new UsagePoint(at, current - perHour * s / 3600.0, reset ?? Reset));
        }
        return list;
    }

    private static DateTimeOffset? Session(IEnumerable<UsagePoint> samples, double current, DateTimeOffset? reset = null) =>
        UsageForecast.TimeToFull(samples, new UsageWindow(current, reset ?? Reset), Now, ForecastOptions.Session);

    [Fact]
    public void NoData_NoForecast()
    {
        Assert.Null(Session([], 60));
        Assert.Null(UsageForecast.TimeToFull(Ramp(60, 20), null, Now, ForecastOptions.Session));
        Assert.Null(UsageForecast.TimeToFull(Ramp(60, 20), new UsageWindow(60, null), Now, ForecastOptions.Session));
    }

    [Fact]
    public void TooFewOrTooShort_NoForecast()
    {
        Assert.Null(Session(Ramp(60, 20).TakeLast(2), 60)); // 3 points with the current one
        Assert.Null(Session(Ramp(60, 20, minutes: 10), 60)); // 5 points but only 10 minutes
    }

    [Fact]
    public void Falling_NoForecast() => Assert.Null(Session(Ramp(40, -10), 40));

    [Fact]
    public void Flat_NoForecast() => Assert.Null(Session(Ramp(40, 0), 40));

    [Fact]
    public void WontReachBeforeReset_NoForecast()
    {
        // 60% at 10%/h needs 4 h, the window renews in 3 h
        Assert.Null(Session(Ramp(60, 10), 60));
    }

    [Fact]
    public void WillReach_LinearPace()
    {
        // 60% at 20%/h → 100% in 2 h
        var at = Session(Ramp(60, 20), 60);
        Assert.NotNull(at);
        Assert.InRange((at!.Value - Now).TotalMinutes, 119, 121);
    }

    [Fact]
    public void IgnoresSamplesFromOtherWindowsAndOlderThanLookback()
    {
        // the previous window (different reset) was falling; old samples outside the hour too
        var samples = Ramp(60, 20);
        samples.AddRange(Ramp(95, -50, minutes: 60, reset: Now.AddHours(-2)));
        samples.Add(new UsagePoint(Now.AddHours(-3), 99, Reset));
        var at = Session(samples, 60);
        Assert.NotNull(at);
        Assert.InRange((at!.Value - Now).TotalMinutes, 115, 125);
    }

    [Fact]
    public void ToleratesResetJitter()
    {
        var samples = Ramp(60, 20, reset: Reset.AddSeconds(1.5));
        Assert.NotNull(Session(samples, 60));
    }

    [Fact]
    public void AlreadyFull_NoForecast() => Assert.Null(Session(Ramp(100, 20), 100));

    [Fact]
    public void Weekly_UsesLongerLookback()
    {
        var reset = Now.AddDays(2);
        var samples = new List<UsagePoint>();
        for (var h = 20; h >= 1; h--) samples.Add(new UsagePoint(Now.AddHours(-h), 70 - 1.0 * h, reset));
        // 70% at 1%/h → 30 h, before the reset in 48 h
        var at = UsageForecast.TimeToFull(samples, new UsageWindow(70, reset), Now, ForecastOptions.Weekly);
        Assert.NotNull(at);
        Assert.InRange((at!.Value - Now).TotalHours, 29.5, 30.5);
        // the session options would not look back that far
        Assert.Null(UsageForecast.TimeToFull(samples, new UsageWindow(70, reset), Now, ForecastOptions.Session));
    }

    [Fact]
    public void Captions()
    {
        var zone = TimeZoneInfo.Utc;
        Assert.Equal("100% às 15:40", UsageForecast.SessionCaption(new DateTimeOffset(2026, 11, 27, 15, 40, 0, TimeSpan.Zero), zone));
        Assert.Equal("100% sex 18:00", UsageForecast.WeeklyCaption(new DateTimeOffset(2026, 11, 27, 18, 0, 0, TimeSpan.Zero), zone));
    }

    [Fact]
    public void History_ForecastFromRecordedReadings()
    {
        var history = new UsageHistory();
        foreach (var p in Ramp(60, 20)) history.Add("a", p.At, p.Percent, p.ResetsAt, 10, Now.AddDays(3));
        var current = new UsageData(new UsageWindow(60, Reset), new UsageWindow(10, Now.AddDays(3)));
        var f = history.Forecast("a", current, Now);
        Assert.NotNull(f.SessionFullAt);
        Assert.Null(f.WeeklyFullAt); // flat week
        Assert.Equal(UsageForecastResult.None, history.Forecast("other", current, Now));
    }
}

public class WeeklyPeaksTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    [Fact]
    public void MergesJitteredResetsPerAccount()
    {
        var r = new DateTimeOffset(2026, 11, 22, 22, 0, 0, TimeSpan.Zero);
        var merged = WeeklyPeaks.MergeWindows(
        [
            new WeeklyPeak("a", r, 40),
            new WeeklyPeak("a", r.AddHours(1), 55),
            new WeeklyPeak("a", r.AddDays(7), 30),
            new WeeklyPeak("b", r, 70),
        ]);
        Assert.Equal(3, merged.Count);
        Assert.Equal(55, merged.Single(m => m.Account == "a" && m.ResetsAt < r.AddDays(1)).PeakPct);
        Assert.Equal(70, merged.Single(m => m.Account == "b").PeakPct);
    }

    [Fact]
    public void SlotsAreCalendarWeeksEndingAtCurrentWindow()
    {
        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero); // Friday
        var windows = new List<WeeklyPeak>
        {
            new("a", new DateTimeOffset(2026, 11, 29, 22, 0, 0, TimeSpan.Zero), 35), // current (Sun this week)
            new("a", new DateTimeOffset(2026, 11, 22, 22, 0, 0, TimeSpan.Zero), 88),
            new("a", new DateTimeOffset(2026, 11, 8, 22, 0, 0, TimeSpan.Zero), 61), // a gap week before
            new("b", new DateTimeOffset(2026, 11, 24, 9, 0, 0, TimeSpan.Zero), 12), // b's previous window (Tue)
        };
        var slots = WeeklyPeaks.Slots(windows, now, 8, Utc);
        Assert.Equal(8, slots.Count);
        Assert.Equal(new DateOnly(2026, 11, 23), slots[^1].WeekStart);
        Assert.True(slots[^1].Current);
        Assert.Equal(35, slots[^1].Peaks["a"]);
        Assert.Equal(12, slots[^1].Peaks["b"]);
        Assert.Equal(88, slots[^2].Peaks["a"]);
        Assert.False(slots[^2].Current);
        Assert.Empty(slots[^3].Peaks);
        Assert.Equal(61, slots[^4].Peaks["a"]);
        Assert.Equal(new DateOnly(2026, 10, 5), slots[0].WeekStart);
    }

    [Fact]
    public void DatabaseBucketsPeakPerResetHour()
    {
        using var db = new ClaudeMonitoring.Core.Storage.Database(":memory:");
        var reset = new DateTimeOffset(2026, 11, 22, 22, 0, 0, TimeSpan.Zero);
        var t0 = reset.AddDays(-3);
        db.AddUsageSample("a", t0, new UsageData(null, new UsageWindow(20, reset.AddSeconds(0.4))));
        db.AddUsageSample("a", t0.AddHours(1), new UsageData(null, new UsageWindow(47.5, reset)));
        db.AddUsageSample("a", t0.AddHours(2), new UsageData(null, new UsageWindow(30, null)));
        db.AddUsageSample("a", t0.AddDays(5), new UsageData(null, new UsageWindow(5, reset.AddDays(7))));
        var buckets = db.LoadWeeklyPeakBuckets(t0.AddMinutes(-1).ToUnixTimeMilliseconds());
        var windows = WeeklyPeaks.MergeWindows(buckets).OrderBy(w => w.ResetsAt).ToList();
        Assert.Equal(2, windows.Count);
        Assert.Equal(47.5, windows[0].PeakPct);
        Assert.Equal(reset, windows[0].ResetsAt);
        Assert.Equal(5, windows[1].PeakPct);
        var rows = db.LoadUsageSamples(0);
        Assert.Equal(reset.AddDays(7).ToUnixTimeMilliseconds(), rows[^1].WeeklyResetsAt);
    }

    [Fact]
    public void NoData_EmptySlotsEndingThisWeek()
    {
        var now = new DateTimeOffset(2026, 11, 30, 1, 0, 0, TimeSpan.Zero); // Monday
        var slots = WeeklyPeaks.Slots([], now, 8, Utc);
        Assert.Equal(8, slots.Count);
        Assert.Equal(new DateOnly(2026, 11, 30), slots[^1].WeekStart);
        Assert.All(slots, s => Assert.Empty(s.Peaks));
    }
}
