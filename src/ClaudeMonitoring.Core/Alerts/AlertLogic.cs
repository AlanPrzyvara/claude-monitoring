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

/// <summary>
/// 80% alerts per account and window, deduplicated by "&lt;label&gt;.&lt;session|weekly&gt;" → reset time (minutes),
/// plus a "renovada" alert when a notified window drops below the threshold with a new reset.
/// Only call with fresh data.
/// </summary>
public static class AlertLogic
{
    public const int Threshold = 80;
    public const string KeyPrefix = "alert.";

    public static List<AlertMessage> Evaluate(string accountId, string label, UsageData data, IReadOnlyList<AlertPeer> peers,
        IAlertStore store, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var messages = new List<AlertMessage>();
        Check("session", "sessão", data.Session);
        Check("weekly", "semana", data.Weekly);
        return messages;

        void Check(string kind, string name, UsageWindow? window)
        {
            if (window is null) return;
            var key = $"{KeyPrefix}{label}.{kind}";
            var resetId = window.ResetsAt is { } r
                ? (r.ToUnixTimeSeconds() / 60).ToString(CultureInfo.InvariantCulture)
                : "none";
            var stored = store.Get(key);
            var pct = window.Percent;
            if (pct >= Threshold)
            {
                if (stored == resetId) return;
                store.Set(key, resetId);
                var when = window.ResetsAt is { } reset
                    ? kind == "session" ? $"Renova {UsageMath.Countdown(reset, now)}" : $"Renova {UsageMath.WeekdayTime(reset, zone)}"
                    : "Sem horário de renovação";
                var suggestion = Suggest(accountId, peers);
                messages.Add(new AlertMessage($"{label}: {name} em {pct}%", suggestion is null ? $"{when}." : $"{when}. {suggestion}"));
            }
            else if (stored is not null && stored != resetId)
            {
                store.Set(key, null);
                messages.Add(new AlertMessage($"{label}: {name} renovada", $"Uso agora em {pct}%."));
            }
        }
    }

    private static string? Suggest(string accountId, IReadOnlyList<AlertPeer> peers)
    {
        var others = peers.Where(p => p.AccountId != accountId).ToList();
        var pick = Recommendation.Pick(others.Select(p => new RecommendationCandidate(p.AccountId, p.Data.SessionPercent, p.Data.WeeklyPercent, p.Stale)));
        var peer = others.FirstOrDefault(p => p.AccountId == pick);
        if (peer is null || peer.Data.SessionPercent >= Threshold || peer.Data.WeeklyPercent >= Threshold) return null;
        return $"Use {peer.Label} (sessão {peer.Data.SessionPercent}%, semana {peer.Data.WeeklyPercent}%).";
    }
}
