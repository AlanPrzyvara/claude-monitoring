namespace ClaudeMonitoring.Core.Usage;

/// <summary>One rate-limit window (5-hour session or 7-day week).</summary>
public sealed record UsageWindow(double? Utilization, DateTimeOffset? ResetsAt)
{
    /// <summary>Utilization rounded to an integer percentage (null utilization counts as 0).</summary>
    public int Percent => UsageMath.RoundPercent(Utilization);
}

/// <summary>Parsed response of the usage endpoint. Any window may be absent.</summary>
public sealed record UsageData(UsageWindow? Session, UsageWindow? Weekly)
{
    public int SessionPercent => Session?.Percent ?? 0;
    public int WeeklyPercent => Weekly?.Percent ?? 0;
}

public enum AccountStatus
{
    Loading,
    Ok,
    LoginExpired,
    Unavailable,
}

/// <summary>Per-account state shown in the UI.</summary>
public sealed record AccountState(
    AccountStatus Status,
    UsageData? Usage = null,
    bool Stale = false,
    string? Message = null,
    DateTimeOffset? UpdatedAt = null)
{
    public static AccountState Loading { get; } = new(AccountStatus.Loading);
    public bool HasUsage => Status == AccountStatus.Ok && Usage is not null;
}
