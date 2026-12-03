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
            _dashboard.Closed += (_, _) =>
            {
                _dashboard = null;
                CollectSoon();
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
            _accountsWindow.Closed += (_, _) =>
            {
                _accountsWindow = null;
                CollectSoon();
            };
        }
        _accountsWindow.ShowSection(section);
        _accountsWindow.Activate();
    }

    /// <summary>
    /// A closed window's native XAML tree is freed only when its managed wrappers are finalized, and an idle tray app
    /// rarely runs a GC: collect once, a moment after the window is gone, off the UI thread.
    /// </summary>
    private static void CollectSoon() => Task.Run(async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    });
}
