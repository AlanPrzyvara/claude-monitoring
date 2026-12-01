using System.Globalization;
using ClaudeMonitoring.Core.Usage;

namespace ClaudeMonitoring.Core.Alerts;

public interface IAlertStore
{
    string? Get(string key);
    void Set(string key, string? value);
}

public sealed class MemoryAlertStore : IAlertStore
{
    private readonly Dictionary<string, string> _values = [];
    public string? Get(string key) => _values.TryGetValue(key, out var v) ? v : null;

    public void Set(string key, string? value)
    {
        if (value is null) _values.Remove(key);
        else _values[key] = value;
    }
}

public sealed record AlertMessage(string Title, string Body);

/// <summary>A fresh usage reading of another account (used to suggest where to switch).</summary>
public sealed record AlertPeer(string AccountId, string Label, UsageData Data, bool Stale);

/// <summary>Which alerts are on (from <see cref="Accounts.AppSettings"/>).</summary>
/// <param name="Thresholds">percentages that notify (once per usage window each)</param>
/// <param name="ForecastAlert">notify once per session when the forecast reaches 100% within <see cref="AlertLogic.ForecastLead"/></param>
public sealed record AlertOptions(IReadOnlyList<int> Thresholds, bool ForecastAlert = false)
{
    public static AlertOptions Default { get; } = new([AlertLogic.DefaultThreshold]);
}

/// <summary>
/// Threshold alerts per account and window, deduplicated by "&lt;label&gt;.&lt;session|weekly&gt;" →
/// "&lt;reset time (minutes)&gt;|&lt;highest threshold notified&gt;" (a bare reset id, written by older versions,
/// means 80%); a "renovada" alert when a notified window drops below the lowest threshold with a new reset;
/// and an optional forecast alert ("&lt;label&gt;.forecast" → session reset id). Only call with fresh data.
/// </summary>
public static class AlertLogic
{
    public const int DefaultThreshold = 80;

    /// <summary>Thresholds offered in the settings.</summary>
    public static readonly int[] AvailableThresholds = [50, 80, 90, 95];

    /// <summary>A peer at or above this (session or week) is not suggested as an alternative.</summary>
    public const int PeerLimit = 80;

    public static readonly TimeSpan ForecastLead = TimeSpan.FromMinutes(30);
    public const string KeyPrefix = "alert.";

    public static List<AlertMessage> Evaluate(string accountId, string label, UsageData data, IReadOnlyList<AlertPeer> peers,
        IAlertStore store, DateTimeOffset now, TimeZoneInfo? zone = null) =>
        Evaluate(accountId, label, data, peers, store, now, AlertOptions.Default, null, zone);

    /// <param name="sessionFullAt">forecast moment the session reaches 100% (see <see cref="UsageForecast"/>), if any</param>
    public static List<AlertMessage> Evaluate(string accountId, string label, UsageData data, IReadOnlyList<AlertPeer> peers,
        IAlertStore store, DateTimeOffset now, AlertOptions options, DateTimeOffset? sessionFullAt, TimeZoneInfo? zone = null)
    {
        var messages = new List<AlertMessage>();
        var thresholds = options.Thresholds.Where(t => t is > 0 and <= 100).Distinct().Order().ToList();
        if (thresholds.Count > 0)
        {
            Check("session", "sessão", data.Session);
            Check("weekly", "semana", data.Weekly);
        }
        if (options.ForecastAlert) CheckForecast();
        return messages;

        void Check(string kind, string name, UsageWindow? window)
        {
            if (window is null) return;
            var key = $"{KeyPrefix}{label}.{kind}";
            var resetId = ResetId(window);
            var (storedReset, storedLevel) = Parse(store.Get(key));
            var pct = window.Percent;
            var crossed = thresholds.LastOrDefault(t => pct >= t);
            if (crossed > 0)
            {
                if (storedReset == resetId && storedLevel >= crossed) return;
                store.Set(key, $"{resetId}|{crossed.ToString(CultureInfo.InvariantCulture)}");
                var when = window.ResetsAt is { } reset
                    ? kind == "session" ? $"Renova {UsageMath.Countdown(reset, now)}" : $"Renova {UsageMath.WeekdayTime(reset, zone)}"
                    : "Sem horário de renovação";
                messages.Add(new AlertMessage($"{label}: {name} em {pct}%", WithSuggestion($"{when}.")));
            }
            else if (storedReset is not null && storedReset != resetId)
            {
                store.Set(key, null);
                messages.Add(new AlertMessage($"{label}: {name} renovada", $"Uso agora em {pct}%."));
            }
        }

        void CheckForecast()
        {
            if (data.Session is not { } session || sessionFullAt is not { } full) return;
            if (session.Percent >= 100 || full - now > ForecastLead) return;
            var key = $"{KeyPrefix}{label}.forecast";
            var resetId = ResetId(session);
            if (store.Get(key) == resetId) return;
            store.Set(key, resetId);
            var minutes = Math.Max(1, (int)Math.Ceiling((full - now).TotalMinutes));
            var renew = session.ResetsAt is { } reset ? $" A sessão renova {UsageMath.Countdown(reset, now)}." : "";
            messages.Add(new AlertMessage($"{label}: sessão chega a 100% em ~{minutes} min",
                WithSuggestion($"No ritmo atual, {UsageForecast.SessionCaption(full, zone)} (agora em {session.Percent}%).{renew}")));
        }

        string WithSuggestion(string body) => Suggest(accountId, peers) is { } s ? $"{body} {s}" : body;
    }

    private static string ResetId(UsageWindow window) => window.ResetsAt is { } r
        ? (r.ToUnixTimeSeconds() / 60).ToString(CultureInfo.InvariantCulture)
        : "none";

    /// <summary>"reset|level" → (reset, level); a bare reset (older versions) means the 80% alert was sent.</summary>
    private static (string? Reset, int Level) Parse(string? stored)
    {
        if (stored is null) return (null, 0);
        var bar = stored.IndexOf('|');
        if (bar < 0) return (stored, DefaultThreshold);
        return (stored[..bar], int.TryParse(stored[(bar + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : DefaultThreshold);
    }

    private static string? Suggest(string accountId, IReadOnlyList<AlertPeer> peers)
    {
        var others = peers.Where(p => p.AccountId != accountId).ToList();
        var pick = Recommendation.Pick(others.Select(p => new RecommendationCandidate(p.AccountId, p.Data.SessionPercent, p.Data.WeeklyPercent, p.Stale)));
        var peer = others.FirstOrDefault(p => p.AccountId == pick);
        if (peer is null || peer.Data.SessionPercent >= PeerLimit || peer.Data.WeeklyPercent >= PeerLimit) return null;
        return $"Use {peer.Label} (sessão {peer.Data.SessionPercent}%, semana {peer.Data.WeeklyPercent}%).";
    }
}
