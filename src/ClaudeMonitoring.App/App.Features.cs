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
        try
        {
            _db = Database.OpenDefault();
        }
        catch (Exception ex)
        {
            Log.Error("database open failed", ex);
        }

        UIElement hoursContent;
        UIElement notesContent = new TextBlock { Text = "Notas indisponíveis.", FontSize = 11 };
        if (_db is not null)
        {
            var db = _db;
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
            _hoursView = new HoursView(_hours, () => Settings.Accounts.ToList());
            hoursContent = _hoursView;
            notesContent = CreateNotesView(db) ?? notesContent;
            _hours.Start();
        }
        else
        {
            hoursContent = new TextBlock { Text = "Banco de dados indisponível — veja app.log.", FontSize = 11, TextWrapping = TextWrapping.Wrap, Width = HoursView.ViewWidth };
        }
        _window!.SetDrawerViews(hoursContent, notesContent);
        _window.DrawerShown += tab =>
        {
            if (tab == "hours") _ = _hoursView?.ReloadAsync();
        };
        OnFeaturesStarted();
    }

    private partial UIElement? CreateNotesView(Database db);

    partial void OnFeaturesStarted();

    partial void OnAccountsChangedCore()
    {
        _ = _hours?.TriggerScanAsync();
        _ = _hoursView?.ReloadAsync();
    }

    partial void OnExitingCore()
    {
        OnFeaturesExiting();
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
