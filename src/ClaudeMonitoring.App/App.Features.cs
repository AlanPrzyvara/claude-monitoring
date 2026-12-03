using ClaudeMonitoring.App.Views;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Hours;
using ClaudeMonitoring.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClaudeMonitoring.App;

/// <summary>Hours tracking, notes and storage wiring.</summary>
public partial class App
{
    private Database? _db;
    private HoursService? _hours;
    private HoursView? _hoursView;

    public Database? Db => _db;
    public HoursService? Hours => _hours;

    partial void OnServicesStartingCore()
    {
        ApplyPendingRestore();
        try
        {
            _db = Database.OpenDefault();
        }
        catch (Exception ex)
        {
            Log.Error("database open failed", ex);
        }
        StartupStep("restore check + database open + migrations");

        UIElement hoursContent;
        UIElement notesContent = new TextBlock { Text = "Notas indisponíveis.", FontSize = 11 };
        if (_db is not null)
        {
            var db = _db;
            SeedUsageHistory(db);
            StartupStep("history seed");
            if (Services.DemoUsageHandler.Enabled) _usage!.UsageFetched += (account, data) => DemoBackfill(db, account.Id, data);
            _usage!.UsageFetched += (account, data) =>
            {
                try
                {
                    db.AddUsageSample(account.Id, DateTimeOffset.UtcNow, data);
                }
                catch (Exception ex)
                {
                    Log.Error("usage sample insert failed", ex);
                }
            };
            _hours = new HoursService(db, () => Settings.Accounts.ToList());
            StartupStep("hours service");
            _hoursView = new HoursView(_hours, () => Settings.Accounts.ToList());
            hoursContent = _hoursView;
            notesContent = CreateNotesView(db) ?? notesContent;
            StartupStep("drawer views");
            _hours.Start();
            StartBackups();
        }
        else
        {
            hoursContent = new TextBlock { Text = "Banco de dados indisponível — veja app.log.", FontSize = 11, TextWrapping = TextWrapping.Wrap, Width = HoursView.ViewWidth };
        }
        StartupStep("hours start + backups");
        _window!.SetDrawerViews(hoursContent, notesContent);
        _window.DrawerShown += tab =>
        {
            if (tab == "hours") _ = _hoursView?.ReloadAsync();
        };
        StartupStep("set drawer views");
        OnFeaturesStarted();
    }

    private partial UIElement? CreateNotesView(Database db);

    private readonly HashSet<string> _demoBackfilled = [];

    /// <summary>
    /// Demo mode: invents 8 weeks of history once per account (forecast + "Pico semanal" have data at once).
    /// Written to the database only with a separate data dir (CLAUDE_MONITORING_DATA_DIR), never the real one.
    /// </summary>
    private void DemoBackfill(Database db, string accountId, Core.Usage.UsageData data)
    {
        lock (_demoBackfilled)
        {
            if (!_demoBackfilled.Add(accountId)) return;
        }
        try
        {
            var now = DateTimeOffset.UtcNow;
            var rows = Services.DemoUsageHandler.Backfill(data, now);
            foreach (var (at, d) in rows) ViewModel.History.Add(accountId, at, d);
            var separateDir = !string.Equals(Path.GetFullPath(AppPaths.DataDir).TrimEnd('\\'), Path.GetFullPath(AppPaths.DefaultDataDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            var key = "demo.backfilled." + accountId;
            if (!separateDir || db.GetValue(key) is not null) return;
            foreach (var (at, d) in rows) db.AddUsageSample(accountId, at, d);
            db.SetValue(key, "1");
        }
        catch (Exception ex)
        {
            Log.Error("demo backfill failed", ex);
        }
    }

    /// <summary>Loads the last day of samples so forecasts work right after start.</summary>
    private void SeedUsageHistory(Database db)
    {
        try
        {
            var from = DateTimeOffset.UtcNow - Core.Usage.UsageHistory.Retention;
            foreach (var r in db.LoadUsageSamples(from.ToUnixTimeMilliseconds()))
            {
                ViewModel.History.Add(r.Account, DateTimeOffset.FromUnixTimeMilliseconds(r.Ts),
                    r.SessionPct, r.SessionResetsAt is { } sr ? DateTimeOffset.FromUnixTimeMilliseconds(sr) : null,
                    r.WeeklyPct, r.WeeklyResetsAt is { } wr ? DateTimeOffset.FromUnixTimeMilliseconds(wr) : null);
            }
        }
        catch (Exception ex)
        {
            Log.Error("usage history seed failed", ex);
        }
    }

    partial void OnFeaturesStarted();

    partial void OnAccountsChangedCore()
    {
        _ = _hours?.TriggerScanAsync();
        _ = _hoursView?.ReloadAsync();
    }

    partial void OnExitingCore()
    {
        OnFeaturesExiting();
        _backupTimer?.Dispose();
        FlushNotes();
        try
        {
            _hours?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            Log.Error("hours dispose", ex);
        }
        _db?.Dispose();
    }

    partial void OnFeaturesExiting();
}
