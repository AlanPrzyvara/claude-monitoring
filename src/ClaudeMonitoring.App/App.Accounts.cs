using ClaudeMonitoring.App.Views;

namespace ClaudeMonitoring.App;

public partial class App
{
    private AccountsWindow? _accountsWindow;

    partial void OpenAccountsWindowCore()
    {
        if (_accountsWindow is null)
        {
            _accountsWindow = new AccountsWindow(this);
            _accountsWindow.Closed += (_, _) => _accountsWindow = null;
        }
        _accountsWindow.Activate();
    }
}
