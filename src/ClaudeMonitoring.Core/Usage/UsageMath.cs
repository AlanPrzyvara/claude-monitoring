namespace ClaudeMonitoring.Core.Usage;

public enum UsageLevel
{
    Green,
    Yellow,
    Red,
}

/// <summary>Pure helpers: rounding, colour thresholds and countdown captions.</summary>
public static class UsageMath
{
    public static int RoundPercent(double? utilization)
    {
        if (utilization is null || double.IsNaN(utilization.Value)) return 0;
        var v = Math.Round(utilization.Value, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(v, 0, 999);
    }

    /// <summary>&lt;50 green, 50..80 inclusive yellow, &gt;80 red (on the rounded percentage).</summary>
    public static UsageLevel LevelFor(int percent) => percent switch
    {
        < 50 => UsageLevel.Green,
        <= 80 => UsageLevel.Yellow,
        _ => UsageLevel.Red,
    };

    /// <summary>RGB (0..255) for a level: green (0.30,0.76,0.48), yellow (0.89,0.73,0.23), red (0.89,0.34,0.30).</summary>
    public static (byte R, byte G, byte B) ColorFor(UsageLevel level) => level switch
    {
        UsageLevel.Green => (77, 194, 122),
        UsageLevel.Yellow => (227, 186, 59),
        _ => (227, 87, 77),
    };

    /// <summary>"em 2h40" / "em 35min" / "agora".</summary>
    public static string Countdown(DateTimeOffset resetsAt, DateTimeOffset now)
    {
        var remaining = resetsAt - now;
        if (remaining <= TimeSpan.Zero) return "agora";
        var totalMinutes = (int)Math.Ceiling(remaining.TotalMinutes);
        if (totalMinutes < 60) return $"em {totalMinutes}min";
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours >= 24)
        {
            var days = hours / 24;
            return $"em {days}d{hours % 24}h";
        }
        return $"em {hours}h{minutes:00}";
    }

    private static readonly string[] DayAbbrev = ["dom", "seg", "ter", "qua", "qui", "sex", "sáb"];

    /// <summary>"dom 22:00" in local time.</summary>
    public static string WeekdayTime(DateTimeOffset resetsAt, TimeZoneInfo? zone = null)
    {
        var local = TimeZoneInfo.ConvertTime(resetsAt, zone ?? TimeZoneInfo.Local);
        return $"{DayAbbrev[(int)local.DayOfWeek]} {local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}";
    }

    public static string SessionCaption(UsageWindow? w, DateTimeOffset now) =>
        w?.ResetsAt is { } r ? $"sessão · {Countdown(r, now)}" : "sessão";

    public static string WeeklyCaption(UsageWindow? w, TimeZoneInfo? zone = null) =>
        w?.ResetsAt is { } r ? $"semana · {WeekdayTime(r, zone)}" : "semana";
}
