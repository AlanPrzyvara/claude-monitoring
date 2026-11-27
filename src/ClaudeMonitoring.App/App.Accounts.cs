using ClaudeMonitoring.App.Views;

namespace ClaudeMonitoring.App;

public partial class App
{
    private AccountsWindow? _accountsWindow;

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
