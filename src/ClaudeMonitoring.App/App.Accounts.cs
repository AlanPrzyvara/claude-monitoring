using ClaudeMonitoring.App.Views;

namespace ClaudeMonitoring.App;

public partial class App
{
    private AccountsWindow? _accountsWindow;

    private DashboardWindow? _dashboard;

    /// <summary>Opens (or brings to front) the dashboard window.</summary>
    public void OpenDashboard(string? page = null)
    {
        if (_dashboard is null)
        {
            _dashboard = new DashboardWindow(this);
            _dashboard.Closed += (s, _) =>
            {
                _dashboard = null;
                CollectSoon(s);
            };
        }
        if (page is not null) _dashboard.Select(page);
        _dashboard.BringToFront();
    }

    /// <summary>Opens "Configurações" on a section ("appearance" or "accounts").</summary>
    public void OpenSettingsWindow(string section)
    {
        if (_accountsWindow is null)
        {
            _accountsWindow = new AccountsWindow(this);
            _accountsWindow.Closed += (s, _) =>
            {
                _accountsWindow = null;
                CollectSoon(s);
            };
        }
        _accountsWindow.ShowSection(section);
        _accountsWindow.Activate();
    }

    /// <summary>
    /// A closed window's native XAML tree is freed only when its managed wrappers are finalized, and an idle tray app
    /// rarely runs a GC: collect once, a moment after the window is gone, off the UI thread. Logs an error if the
    /// window survives, which means something still references it and its whole XAML tree is leaked.
    /// </summary>
    private static void CollectSoon(object closed)
    {
        var weak = new WeakReference(closed);
        var name = closed.GetType().Name;
        Task.Run(async () =>
        {
            // a window still finishing an async load is freed a little later: report only what survives both passes
            foreach (var seconds in (int[])[2, 30])
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                if (!weak.IsAlive) return;
            }
            Core.Log.Error($"{name} still in memory after closing (memory leak)");
        });
    }
}
