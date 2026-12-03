using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Alerts;
using ClaudeMonitoring.Core.Storage;
using ClaudeMonitoring.Core.Usage;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace ClaudeMonitoring.App;

/// <summary>Windows toast notifications (usage threshold and forecast alerts, renewals, test).</summary>
public partial class App
{
    private bool _notificationsRegistered;
    private readonly object _alertGate = new();

    private sealed class DbAlertStore(Database db) : IAlertStore
    {
        public string? Get(string key) => db.GetValue(key);
        public void Set(string key, string? value) => db.SetValue(key, value);
    }

    partial void OnFeaturesStarted()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, _) => _dispatcher?.TryEnqueue(() => _window?.ShowWindow());
            AppNotificationManager.Default.Register();
            _notificationsRegistered = true;
        }
        catch (Exception ex)
        {
            Log.Error("notification registration failed", ex);
        }
        if (_usage is not null) _usage.UsageFetched += OnUsageFetchedForAlerts;
        StartupStep("notifications register");
        OnHooksStarted();
        StartupStep("hooks settings");
    }

    partial void OnHooksStarted();

    private void OnUsageFetchedForAlerts(AccountConfig account, UsageData data)
    {
        if (!Settings.NotificationsEnabled || _db is null || _usage is null) return;
        try
        {
            var peers = Settings.Accounts
                .Select(a => (a, s: _usage.GetState(a.Id)))
                .Where(x => x.s.HasUsage)
                .Select(x => new AlertPeer(x.a.Id, x.a.Label, x.s.Usage!, x.s.Stale))
                .ToList();
            var now = DateTimeOffset.UtcNow;
            var options = new AlertOptions(Settings.AlertThresholds.ToList(), Settings.ForecastAlertEnabled);
            var sessionFullAt = options.ForecastAlert ? ViewModel.History.Forecast(account.Id, data, now).SessionFullAt : null;
            List<AlertMessage> messages;
            lock (_alertGate)
            {
                messages = AlertLogic.Evaluate(account.Id, account.Label, data, peers, new DbAlertStore(_db), now, options, sessionFullAt);
            }
            foreach (var m in messages) ShowNotification(m.Title, m.Body);
        }
        catch (Exception ex)
        {
            Log.Error("alert evaluation failed", ex);
        }
    }

    public void ShowNotification(string title, string body)
    {
        if (!_notificationsRegistered) return;
        try
        {
            var n = new AppNotificationBuilder().AddText(title).AddText(body).BuildNotification();
            AppNotificationManager.Default.Show(n);
        }
        catch (Exception ex)
        {
            Log.Error("notification failed", ex);
        }
    }

    partial void SendTestNotificationCore()
    {
        var acc = ViewModel.TrayAccount;
        var body = acc?.State.Usage is { } u
            ? $"{acc.Label}: sessão {u.SessionPercent}% · semana {u.WeeklyPercent}%"
            : "As notificações estão funcionando.";
        ShowNotification("Claude Monitoring — teste", body);
    }

    partial void OnFeaturesExiting()
    {
        if (!_notificationsRegistered) return;
        try
        {
            AppNotificationManager.Default.Unregister();
        }
        catch
        {
            // ignore
        }
    }
}
