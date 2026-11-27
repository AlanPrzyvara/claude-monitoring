using ClaudeMonitoring.Core.Usage;

namespace ClaudeMonitoring.Core.Tests;

public class UsageParserTests
{
    [Fact]
    public void ParsesBothWindows_WithFractionalAndNonFractionalIso()
    {
        const string json = """
        {
          "five_hour": { "utilization": 42.4, "resets_at": "2026-11-27T15:00:00.123456+00:00" },
          "seven_day": { "utilization": 17, "resets_at": "2026-11-30T01:00:00Z" },
          "seven_day_opus": null,
          "extra_usage": { "is_enabled": false },
          "something_new": [1, 2, 3]
        }
        """;
        var data = UsageParser.Parse(json);
        Assert.NotNull(data.Session);
        Assert.Equal(42.4, data.Session!.Utilization);
        Assert.Equal(42, data.SessionPercent);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 15, 0, 0, TimeSpan.Zero).AddTicks(1234560), data.Session.ResetsAt);
        Assert.Equal(17, data.WeeklyPercent);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 1, 0, 0, TimeSpan.Zero), data.Weekly!.ResetsAt);
    }

    [Fact]
    public void ToleratesNullAndMissingWindows()
    {
        var data = UsageParser.Parse("""{ "five_hour": null }""");
        Assert.Null(data.Session);
        Assert.Null(data.Weekly);
        Assert.Equal(0, data.SessionPercent);
        Assert.Equal(0, data.WeeklyPercent);
    }

    [Fact]
    public void ToleratesNullFieldsInsideWindow()
    {
        var data = UsageParser.Parse("""{ "five_hour": { "utilization": null, "resets_at": null }, "seven_day": {} }""");
        Assert.NotNull(data.Session);
        Assert.Null(data.Session!.Utilization);
        Assert.Null(data.Session.ResetsAt);
        Assert.NotNull(data.Weekly);
        Assert.Equal(0, data.WeeklyPercent);
    }

    [Theory]
    [InlineData("2026-01-02T03:04:05Z")]
    [InlineData("2026-01-02T03:04:05.5Z")]
    [InlineData("2026-01-02T03:04:05.123Z")]
    [InlineData("2026-01-02T03:04:05.123456789+00:00")]
    [InlineData("2026-01-02T03:04:05")]
    public void ParsesIsoVariants(string iso)
    {
        var v = UsageParser.ParseIso(iso);
        Assert.NotNull(v);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5), new DateTime(v!.Value.UtcDateTime.Ticks - v.Value.UtcDateTime.Ticks % TimeSpan.TicksPerSecond));
        Assert.Equal(TimeSpan.Zero, v.Value.Offset);
    }

    [Fact]
    public void ParsesOffsetIso()
    {
        var v = UsageParser.ParseIso("2026-01-02T03:04:05-03:00");
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 6, 4, 5, TimeSpan.Zero), v);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a date")]
    public void InvalidIsoIsNull(string? iso) => Assert.Null(UsageParser.ParseIso(iso));
}

public class UsageMathTests
{
    [Theory]
    [InlineData(0, UsageLevel.Green)]
    [InlineData(49, UsageLevel.Green)]
    [InlineData(50, UsageLevel.Yellow)]
    [InlineData(80, UsageLevel.Yellow)]
    [InlineData(81, UsageLevel.Red)]
    [InlineData(100, UsageLevel.Red)]
    public void ColorThresholds(int pct, UsageLevel expected) => Assert.Equal(expected, UsageMath.LevelFor(pct));

    [Theory]
    [InlineData(49.5, 50)]
    [InlineData(49.4, 49)]
    [InlineData(80.4, 80)]
    [InlineData(null, 0)]
    public void Rounding(double? value, int expected) => Assert.Equal(expected, UsageMath.RoundPercent(value));

    [Fact]
    public void CountdownFormats()
    {
        var now = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        Assert.Equal("em 2h40", UsageMath.Countdown(now.AddMinutes(160), now));
        Assert.Equal("em 35min", UsageMath.Countdown(now.AddMinutes(35), now));
        Assert.Equal("em 1h00", UsageMath.Countdown(now.AddMinutes(60), now));
        Assert.Equal("agora", UsageMath.Countdown(now.AddMinutes(-1), now));
    }

    [Fact]
    public void WeekdayCaption()
    {
        // 2026-11-29 is a Sunday
        var reset = new DateTimeOffset(2026, 11, 29, 22, 0, 0, TimeSpan.Zero);
        Assert.Equal("dom 22:00", UsageMath.WeekdayTime(reset, TimeZoneInfo.Utc));
    }
}

public class RecommendationTests
{
    private static RecommendationCandidate C(string id, int s, int w, bool stale = false) => new(id, s, w, stale);

    [Fact]
    public void LowestWeeklyWins() =>
        Assert.Equal("b", Recommendation.Pick([C("a", 10, 60), C("b", 50, 20)]));

    [Fact]
    public void CloseWeeklyLowerSessionWins() =>
        Assert.Equal("b", Recommendation.Pick([C("a", 70, 20), C("b", 10, 24)]));

    [Fact]
    public void WeeklyGapAboveFiveKeepsLowestWeekly() =>
        Assert.Equal("a", Recommendation.Pick([C("a", 70, 20), C("b", 10, 26)]));

    [Fact]
    public void ExcludesExhaustedAccounts()
    {
        Assert.Equal("b", Recommendation.Pick([C("a", 100, 5), C("b", 10, 90)]));
        Assert.Equal("b", Recommendation.Pick([C("a", 5, 100), C("b", 10, 90)]));
        Assert.Null(Recommendation.Pick([C("a", 100, 5)]));
    }

    [Fact]
    public void FreshPreferredOverStale() =>
        Assert.Equal("b", Recommendation.Pick([C("a", 0, 0, stale: true), C("b", 40, 60)]));

    [Fact]
    public void StaleUsedWhenNothingFresh() =>
        Assert.Equal("a", Recommendation.Pick([C("a", 0, 0, stale: true)]));

    [Fact]
    public void EmptyIsNull() => Assert.Null(Recommendation.Pick([]));
}
