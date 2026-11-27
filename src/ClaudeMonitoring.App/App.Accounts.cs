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
            _dashboard.Closed += (_, _) => _dashboard = null;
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
            _accountsWindow.Closed += (_, _) => _accountsWindow = null;
        }
        _accountsWindow.ShowSection(section);
        _accountsWindow.Activate();
    }
}
