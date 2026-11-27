using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Auth;
using ClaudeMonitoring.Core.Usage;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Contas e login…": manage accounts, Claude Code config dirs and the optional browser login.</summary>
public sealed partial class AccountsWindow : Window
{
    private static readonly SolidColorBrush Grey = new(Color.FromArgb(255, 154, 154, 163));
    private static readonly SolidColorBrush Warn = new(Color.FromArgb(255, 224, 160, 96));
    private static readonly SolidColorBrush CardBg = new(Color.FromArgb(255, 38, 38, 46));

    private readonly App _app;
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Warn };
    private readonly TextBox _newCcLabel = new() { PlaceholderText = "Nome (ex.: Pessoal)", Width = 170 };
    private readonly TextBox _newCcDir = new() { PlaceholderText = AppPaths.DefaultClaudeConfigDir, Width = 260 };
    private readonly TextBox _newBrowserLabel = new() { PlaceholderText = "Nome (ex.: Trabalho)", Width = 170 };
    private readonly TextBox _pasteCode = new() { PlaceholderText = "cole aqui o código (código#estado)", Width = 300 };
    private readonly StackPanel _manualPanel = new() { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = Visibility.Collapsed };
    private CancellationTokenSource? _loginCts;
    private AuthorizationRequest? _manualRequest;
    private string? _manualLabel;
    private string? _reloginAccountId;

    public AccountsWindow(App app)
    {
        _app = app;
        Title = "Claude Monitoring — Contas e login";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        AppWindow.Resize(new SizeInt32(640, 760));
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(255, 31, 31, 36)), RequestedTheme = ElementTheme.Dark };
        root.Children.Add(new ScrollViewer { Content = BuildLayout(), Padding = new Thickness(20) });
        Content = root;
        Closed += (_, _) => _loginCts?.Cancel();
        Rebuild();
    }

    private StackPanel BuildLayout()
    {
        var p = new StackPanel { Spacing = 14 };
        p.Children.Add(Header("Contas"));
        p.Children.Add(_list);
        p.Children.Add(_status);

        p.Children.Add(Header("Adicionar conta do Claude Code (recomendado)"));
        p.Children.Add(Note("Usa o login que o Claude Code já salvou em <pasta>\\.credentials.json. O app só lê esse arquivo e nunca renova o token. " +
                            "Para uma segunda conta, use outra pasta (variável CLAUDE_CONFIG_DIR do Claude Code)."));
        var ccRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        ccRow.Children.Add(_newCcLabel);
        ccRow.Children.Add(_newCcDir);
        var addCc = new Button { Content = "Adicionar" };
        addCc.Click += (_, _) => AddClaudeCodeAccount();
        ccRow.Children.Add(addCc);
        p.Children.Add(ccRow);

        p.Children.Add(Header("Entrar pelo navegador (opcional)"));
        p.Children.Add(Note("⚠ Não oficial: usa o mesmo fluxo OAuth do Claude Code e pode parar de funcionar a qualquer momento. " +
                            "Os tokens ficam criptografados (DPAPI) em %LOCALAPPDATA%\\ClaudeMonitoring\\tokens."));
        var brRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        brRow.Children.Add(_newBrowserLabel);
        var login = new Button { Content = "Entrar pelo navegador" };
        login.Click += async (_, _) => await BrowserLoginAsync(null, string.IsNullOrWhiteSpace(_newBrowserLabel.Text) ? "Navegador" : _newBrowserLabel.Text.Trim());
        brRow.Children.Add(login);
        var manual = new Button { Content = "Login manual…" };
        ToolTipService.SetToolTip(manual, "Se o retorno automático não funcionar: abre o navegador e você cola o código exibido.");
        manual.Click += (_, _) => StartManualLogin(string.IsNullOrWhiteSpace(_newBrowserLabel.Text) ? "Navegador" : _newBrowserLabel.Text.Trim());
        brRow.Children.Add(manual);
        p.Children.Add(brRow);

        _manualPanel.Children.Add(_pasteCode);
        var confirm = new Button { Content = "Confirmar código" };
        confirm.Click += async (_, _) => await FinishManualLoginAsync();
        _manualPanel.Children.Add(confirm);
        p.Children.Add(_manualPanel);
        return p;
    }

    private static TextBlock Header(string text) => new() { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };

    private static TextBlock Note(string text) => new() { Text = text, FontSize = 12, Foreground = Grey, TextWrapping = TextWrapping.Wrap };

    private void Rebuild()
    {
        _list.Children.Clear();
        foreach (var account in _app.Settings.Accounts.ToList())
        {
            _list.Children.Add(AccountRow(account));
        }
    }

    private Border AccountRow(AccountConfig account)
    {
        var panel = new StackPanel { Spacing = 6 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var label = new TextBox { Text = account.Label, Width = 170 };
        label.LostFocus += (_, _) =>
        {
            var v = label.Text.Trim();
            if (v.Length > 0 && v != account.Label)
            {
                account.Label = v;
                _app.AccountsChanged();
            }
        };
        top.Children.Add(label);
        top.Children.Add(new TextBlock
        {
            Text = account.IsBrowser ? "login pelo navegador" : "login do Claude Code",
            Foreground = Grey,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(top);

        var dirRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var dir = new TextBox
        {
            Text = account.ConfigDir ?? "",
            PlaceholderText = account.IsBrowser ? "pasta do Claude Code para horas (opcional)" : AppPaths.DefaultClaudeConfigDir,
            Width = 360,
        };
        ToolTipService.SetToolTip(dir, account.IsBrowser
            ? "Opcional: pasta de configuração do Claude Code cujas sessões contam horas para esta conta."
            : "Pasta de configuração do Claude Code (credencial e transcrições).");
        dir.LostFocus += (_, _) =>
        {
            var v = dir.Text.Trim();
            var newValue = v.Length == 0 ? null : v;
            if (newValue != account.ConfigDir)
            {
                account.ConfigDir = newValue;
                _app.AccountsChanged();
                Rebuild();
            }
        };
        dirRow.Children.Add(dir);
        panel.Children.Add(dirRow);

        panel.Children.Add(new TextBlock { Text = StatusFor(account), FontSize = 12, Foreground = Grey, TextWrapping = TextWrapping.Wrap });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (account.IsBrowser)
        {
            var relogin = new Button { Content = "Entrar novamente" };
            relogin.Click += async (_, _) => await BrowserLoginAsync(account.Id, account.Label);
            buttons.Children.Add(relogin);
            var logout = new Button { Content = "Sair" };
            logout.Click += (_, _) =>
            {
                if (account.TokenId is not null) _app.Tokens.Delete(account.TokenId);
                _app.AccountsChanged();
                Rebuild();
            };
            buttons.Children.Add(logout);
        }
        var remove = new Button { Content = "Remover", IsEnabled = _app.Settings.Accounts.Count > 1 };
        remove.Click += async (_, _) =>
        {
            if (!await _app.ConfirmAsync(Content.XamlRoot, "Remover conta", $"Remover \"{account.Label}\" do monitor? O histórico de horas é mantido.", "Remover")) return;
            if (account.IsBrowser && account.TokenId is not null) _app.Tokens.Delete(account.TokenId);
            _app.Settings.Accounts.RemoveAll(a => a.Id == account.Id);
            _app.AccountsChanged();
            Rebuild();
        };
        buttons.Children.Add(remove);
        panel.Children.Add(buttons);

        return new Border { Background = CardBg, CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Child = panel };
    }

    private string StatusFor(AccountConfig account)
    {
        if (account.IsBrowser)
        {
            var tokens = account.TokenId is null ? null : _app.Tokens.Load(account.TokenId);
            if (tokens is null) return "Sem login — clique em \"Entrar novamente\".";
            var email = string.IsNullOrEmpty(account.Email) ? "" : $"{account.Email} · ";
            return $"{email}token válido até {tokens.ExpiresAt.ToLocalTime():dd/MM HH:mm} (renovado automaticamente)";
        }
        var dir = account.EffectiveConfigDir ?? AppPaths.DefaultClaudeConfigDir;
        var cred = ClaudeCodeCredentials.Read(dir, DateTimeOffset.UtcNow);
        return cred.Status switch
        {
            CredentialStatus.Ok => $"Credencial encontrada em {dir}",
            CredentialStatus.Expired => $"Credencial expirada em {dir} — abra o Claude Code nessa conta para renovar.",
            CredentialStatus.Invalid => $"Arquivo de credencial inválido em {dir}.",
            _ => $"Nenhuma credencial em {dir} — faça login no Claude Code.",
        };
    }

    private void AddClaudeCodeAccount()
    {
        var label = string.IsNullOrWhiteSpace(_newCcLabel.Text) ? "Claude" : _newCcLabel.Text.Trim();
        var dir = string.IsNullOrWhiteSpace(_newCcDir.Text) ? AppPaths.DefaultClaudeConfigDir : _newCcDir.Text.Trim();
        if (!Directory.Exists(dir))
        {
            _status.Text = $"Pasta não encontrada: {dir}";
            return;
        }
        _app.Settings.Accounts.Add(new AccountConfig { Label = label, Kind = AccountKinds.ClaudeCode, ConfigDir = dir });
        _newCcLabel.Text = "";
        _newCcDir.Text = "";
        _status.Text = "";
        _app.AccountsChanged();
        Rebuild();
    }

    private static void OpenBrowser(Uri url)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
    }

    private async Task BrowserLoginAsync(string? existingAccountId, string label)
    {
        _loginCts?.Cancel();
        _loginCts = new CancellationTokenSource();
        var ct = _loginCts.Token;
        _status.Text = "Aguardando o login no navegador… (até 5 minutos)";
        try
        {
            var tokens = await Task.Run(() => _app.OAuth.LoginWithBrowserAsync(OpenBrowser, ct), ct);
            await CompleteLoginAsync(existingAccountId, label, tokens);
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Login cancelado.";
        }
        catch (Exception ex)
        {
            Log.Error("browser login failed", ex);
            _status.Text = "Falha no login: " + ex.Message + " — tente o \"Login manual…\".";
        }
    }

    private void StartManualLogin(string label)
    {
        _manualRequest = OAuthClient.CreateAuthorizationRequest(OAuthClient.ManualRedirectUri);
        _manualLabel = label;
        _reloginAccountId = null;
        _manualPanel.Visibility = Visibility.Visible;
        _status.Text = "Faça login na página aberta e cole aqui o código exibido.";
        OpenBrowser(_manualRequest.Url);
    }

    private async Task FinishManualLoginAsync()
    {
        if (_manualRequest is null || string.IsNullOrWhiteSpace(_pasteCode.Text)) return;
        try
        {
            var tokens = await _app.OAuth.ExchangePastedCodeAsync(_pasteCode.Text, _manualRequest, CancellationToken.None);
            _pasteCode.Text = "";
            _manualPanel.Visibility = Visibility.Collapsed;
            await CompleteLoginAsync(_reloginAccountId, _manualLabel ?? "Navegador", tokens);
            _manualRequest = null;
        }
        catch (Exception ex)
        {
            Log.Error("manual login failed", ex);
            _status.Text = "Falha no login manual: " + ex.Message;
        }
    }

    private async Task CompleteLoginAsync(string? existingAccountId, string label, OAuthTokens tokens)
    {
        var account = existingAccountId is null ? null : _app.Settings.Accounts.FirstOrDefault(a => a.Id == existingAccountId);
        if (account is null)
        {
            account = new AccountConfig { Label = label, Kind = AccountKinds.Browser, TokenId = Guid.NewGuid().ToString("N") };
            _app.Settings.Accounts.Add(account);
        }
        account.TokenId ??= Guid.NewGuid().ToString("N");
        _app.Tokens.Save(account.TokenId, tokens);
        account.Email = await _app.UsageClient.TryGetEmailAsync(tokens.AccessToken, CancellationToken.None) ?? account.Email;
        _status.Text = "Login concluído.";
        _app.AccountsChanged();
        _app.BringToFront();
        Activate();
        Rebuild();
    }
}
