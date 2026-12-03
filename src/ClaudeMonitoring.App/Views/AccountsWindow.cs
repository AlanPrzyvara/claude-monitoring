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

/// <summary>
/// "Configurações": <b>Aparência</b> (backdrop, opacities, accent) and <b>Contas</b> (accounts, Claude Code
/// config dirs and the optional browser login).
/// </summary>
public sealed partial class AccountsWindow : Window
{
    private readonly App _app;
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly Border _statusBar;
    private readonly TextBox _newCcLabel = Field("Nome (ex.: Pessoal)");
    private readonly TextBox _newCcDir = Field(AppPaths.DefaultClaudeConfigDir);
    private readonly TextBox _newBrowserLabel = Field("Nome (ex.: Trabalho)");
    private readonly TextBox _pasteCode = Field("cole aqui o código (código#estado)");
    private readonly Grid _manualPanel = new() { ColumnSpacing = 8, Visibility = Visibility.Collapsed };
    private CancellationTokenSource? _loginCts;
    private AuthorizationRequest? _manualRequest;
    private string? _manualLabel;
    private string? _reloginAccountId;
    private readonly Border _sectionHost = new();
    private readonly UIElement _accountsPage;
    private readonly UIElement _appearancePage;
    private readonly UIElement _shortcutsPage;
    private readonly UIElement _aboutPage;
    private readonly UIElement _sheetsPage;
    private readonly UIElement _generalPage;
    private readonly UIElement _dataPage;
    private readonly List<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton> _sections;
    private readonly ScrollViewer _scroller;

    public AccountsWindow(App app)
    {
        _app = app;
        _status.Foreground = Theme.Warning;
        _statusBar = new Border
        {
            Background = Theme.WarningSoft,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 9),
            Child = _status,
            Visibility = Visibility.Collapsed,
        };
        _status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            _statusBar.Visibility = string.IsNullOrEmpty(_status.Text) ? Visibility.Collapsed : Visibility.Visible);
        var root = WindowChrome.Apply(this, "Claude Monitoring — Configurações");
        var scale = (WinRT.Interop.WindowNative.GetWindowHandle(this) is var h && GetDpiForWindow(h) is var dpi and > 0) ? dpi / 96.0 : 1.0;
        AppWindow.Resize(new SizeInt32((int)(640 * scale), (int)(800 * scale)));
        _accountsPage = BuildLayout();
        _appearancePage = new AppearancePage(app);
        _shortcutsPage = new ShortcutsPage(app);
        _aboutPage = new AboutPage(app);
        _sheetsPage = new SheetsPage(app);
        _generalPage = new GeneralPage(app);
        _dataPage = new DataPage(app);

        var page = new StackPanel { Spacing = 14 };
        var title = Theme.Text("Configurações", "DisplayTextStyle");
        title.FontSize = 24;
        page.Children.Add(title);
        var (track, items) = Theme.Segmented(["Geral", "Aparência", "Contas", "Atalhos", "Sheets", "Dados", "Sobre"], 1,
            i => ShowSection(i switch { 0 => "general", 2 => "accounts", 3 => "shortcuts", 4 => "sheets", 5 => "data", 6 => "about", _ => "appearance" }),
            weights: [0.85, 1.1, 0.9, 0.9, 0.85, 0.8, 0.8]);
        _sections = items;
        track.HorizontalAlignment = HorizontalAlignment.Left;
        track.Width = 584;
        page.Children.Add(track);
        page.Children.Add(_sectionHost);
        _sectionHost.Child = _appearancePage;

        var scroller = _scroller = new ScrollViewer { Content = page, Padding = new Thickness(28, 6, 28, 24) };
        Grid.SetRow(scroller, 1);
        // open without a focused text box (no caret / accent underline)
        scroller.IsTabStop = true;
        scroller.UseSystemFocusVisuals = false;
        root.Loaded += (_, _) => scroller.Focus(FocusState.Pointer);
        root.Children.Add(scroller);
        Content = root;
        Closed += static (s, _) => ((AccountsWindow)s)._loginCts?.Cancel(); // static: see DashboardWindow
        Rebuild();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>Shows "general", "appearance", "accounts", "shortcuts", "sheets", "data" or "about".</summary>
    public void ShowSection(string section)
    {
        var index = section switch { "general" => 0, "accounts" => 2, "shortcuts" => 3, "sheets" => 4, "data" => 5, "about" => 6, _ => 1 };
        Theme.Select(_sections, index);
        _sectionHost.Child = index switch
        {
            0 => _generalPage,
            2 => _accountsPage,
            3 => _shortcutsPage,
            4 => _sheetsPage,
            5 => _dataPage,
            6 => _aboutPage,
            _ => _appearancePage,
        };
        _scroller.ChangeView(null, 0, null, true);
    }

    private static TextBox Field(string placeholder) => new()
    {
        PlaceholderText = placeholder,
        Style = Theme.Style("FieldTextBoxStyle"),
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    private static Grid Row(params (UIElement Element, GridLength Width)[] cells)
    {
        var g = new Grid { ColumnSpacing = 8 };
        for (var i = 0; i < cells.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = cells[i].Width });
            Grid.SetColumn((FrameworkElement)cells[i].Element, i);
            g.Children.Add(cells[i].Element);
        }
        return g;
    }

    private static readonly GridLength Star = new(1, GridUnitType.Star);

    private StackPanel BuildLayout()
    {
        var p = new StackPanel { Spacing = 12 };
        p.Children.Add(Note("Cada conta mostra um cartão no monitor. A conta com mais folga é marcada como recomendada."));

        p.Children.Add(_list);
        p.Children.Add(_statusBar);

        p.Children.Add(Header("Adicionar conta do Claude Code"));
        var cc = new StackPanel { Spacing = 10 };
        var ccTitle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        ccTitle.Children.Add(Theme.Text("Login do Claude Code", "BodyStrongTextStyle"));
        ccTitle.Children.Add(Theme.Chip("recomendado", Theme.AccentSoft, Theme.Get<Brush>("TextPrimaryBrush")));
        cc.Children.Add(ccTitle);
        cc.Children.Add(Note("Usa o login que o Claude Code já salvou em <pasta>\\.credentials.json. O app só lê esse arquivo e nunca renova o token. " +
                             "Para uma segunda conta, use outra pasta (variável CLAUDE_CONFIG_DIR do Claude Code)."));
        var addCc = new Button { Content = "Adicionar", Style = Theme.Style("PrimaryButtonStyle") };
        addCc.Click += (_, _) => AddClaudeCodeAccount();
        cc.Children.Add(Row((_newCcLabel, new GridLength(150)), (_newCcDir, Star), (addCc, GridLength.Auto)));
        p.Children.Add(Theme.Card(cc, new Thickness(16, 14, 16, 16)));

        p.Children.Add(Header("Entrar pelo navegador (opcional)"));
        var br = new StackPanel { Spacing = 10 };
        var warn = new Grid { ColumnSpacing = 10 };
        warn.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        warn.ColumnDefinitions.Add(new ColumnDefinition { Width = Star });
        var warnIcon = Theme.Icon("\uE7BA", 14, Theme.Warning);
        warnIcon.VerticalAlignment = VerticalAlignment.Top;
        warnIcon.Margin = new Thickness(0, 1, 0, 0);
        warn.Children.Add(warnIcon);
        var warnText = Note("Não oficial: usa o mesmo fluxo OAuth do Claude Code e pode parar de funcionar a qualquer momento. " +
                            "Os tokens ficam criptografados (DPAPI) em %LOCALAPPDATA%\\ClaudeMonitoring\\tokens.");
        Grid.SetColumn(warnText, 1);
        warn.Children.Add(warnText);
        br.Children.Add(new Border { Background = Theme.WarningSoft, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 10), Child = warn });
        var login = new Button { Content = "Entrar pelo navegador", Style = Theme.Style("PrimaryButtonStyle") };
        login.Click += async (_, _) => await BrowserLoginAsync(null, string.IsNullOrWhiteSpace(_newBrowserLabel.Text) ? "Navegador" : _newBrowserLabel.Text.Trim());
        var manual = new Button { Content = "Login manual…", Style = Theme.Style("SecondaryButtonStyle") };
        ToolTipService.SetToolTip(manual, "Se o retorno automático não funcionar: abre o navegador e você cola o código exibido.");
        manual.Click += (_, _) => StartManualLogin(string.IsNullOrWhiteSpace(_newBrowserLabel.Text) ? "Navegador" : _newBrowserLabel.Text.Trim());
        br.Children.Add(Row((_newBrowserLabel, Star), (login, GridLength.Auto), (manual, GridLength.Auto)));

        var confirm = new Button { Content = "Confirmar código", Style = Theme.Style("PrimaryButtonStyle") };
        confirm.Click += async (_, _) => await FinishManualLoginAsync();
        _manualPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = Star });
        _manualPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(confirm, 1);
        _manualPanel.Children.Add(_pasteCode);
        _manualPanel.Children.Add(confirm);
        br.Children.Add(_manualPanel);
        p.Children.Add(Theme.Card(br, new Thickness(16, 14, 16, 16)));
        return p;
    }

    internal static TextBlock Header(string text)
    {
        var t = Theme.Text(text, "BodyStrongTextStyle");
        t.FontSize = 14;
        t.Margin = new Thickness(2, 10, 0, 0);
        return t;
    }

    internal static TextBlock Note(string text)
    {
        var t = Theme.Text(text, "CaptionTextStyle");
        t.FontSize = 12;
        t.LineHeight = 18;
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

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
        var panel = new StackPanel { Spacing = 10 };
        var label = new TextBox { Text = account.Label, Style = Theme.Style("FieldTextBoxStyle"), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTipService.SetToolTip(label, "Nome exibido no cartão");
        label.LostFocus += (_, _) =>
        {
            var v = label.Text.Trim();
            if (v.Length > 0 && v != account.Label)
            {
                account.Label = v;
                _app.AccountsChanged();
            }
        };
        var index = _app.Settings.Accounts.IndexOf(account);
        var color = Theme.BrushFromHex(HoursView.Palette[Math.Max(0, index) % HoursView.Palette.Length]);
        var avatar = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = color,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = account.Label.Length > 0 ? account.Label[..1].ToUpperInvariant() : "?",
                FontWeight = FontWeights.Bold,
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 20, 20, 24)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var kind = Theme.Chip(account.IsBrowser ? "navegador" : "Claude Code", Theme.Get<Brush>("ControlFillBrush"), Theme.TextSecondary,
            account.IsBrowser ? "\uE774" : "\uE756");
        panel.Children.Add(Row((avatar, GridLength.Auto), (label, Star), (kind, GridLength.Auto)));

        var dir = new TextBox
        {
            Text = account.ConfigDir ?? "",
            PlaceholderText = account.IsBrowser ? "pasta do Claude Code para horas (opcional)" : AppPaths.DefaultClaudeConfigDir,
            Style = Theme.Style("FieldTextBoxStyle"),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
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
        var folderIcon = Theme.Icon("\uE8B7", 13, Theme.TextTertiary);
        folderIcon.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(Row((folderIcon, new GridLength(32)), (dir, Star)));

        var (statusText, ok) = StatusFor(account);
        var statusIcon = Theme.Icon(ok ? "\uE73E" : "\uE7BA", 12, ok ? Theme.Success : Theme.Warning);
        statusIcon.VerticalAlignment = VerticalAlignment.Top;
        statusIcon.Margin = new Thickness(0, 2, 0, 0);
        var statusLine = Note(statusText);
        if (!ok) statusLine.Foreground = Theme.Warning;
        var statusRow = Row((statusIcon, new GridLength(32)), (statusLine, Star));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        if (account.IsBrowser)
        {
            var relogin = new Button { Content = "Entrar novamente", Style = Theme.Style("SecondaryButtonStyle") };
            relogin.Click += async (_, _) => await BrowserLoginAsync(account.Id, account.Label);
            buttons.Children.Add(relogin);
            var logout = new Button { Content = "Sair", Style = Theme.Style("SecondaryButtonStyle") };
            logout.Click += (_, _) =>
            {
                if (account.TokenId is not null) _app.Tokens.Delete(account.TokenId);
                _app.AccountsChanged();
                Rebuild();
            };
            buttons.Children.Add(logout);
        }
        var removeContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        removeContent.Children.Add(Theme.Icon("\uE74D", 12));
        removeContent.Children.Add(new TextBlock { Text = "Remover" });
        var remove = new Button
        {
            Content = removeContent,
            Style = Theme.Style("SubtleButtonStyle"),
            Foreground = Theme.Error,
            Padding = new Thickness(10, 6, 12, 6),
            FontSize = 13,
            IsEnabled = _app.Settings.Accounts.Count > 1,
        };
        ToolTipService.SetToolTip(remove, _app.Settings.Accounts.Count > 1 ? "Remover esta conta do monitor" : "É preciso manter ao menos uma conta");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "Remover");
        remove.Click += async (_, _) =>
        {
            if (!await _app.ConfirmAsync(Content.XamlRoot, "Remover conta", $"Remover \"{account.Label}\" do monitor? O histórico de horas é mantido.", "Remover")) return;
            if (account.IsBrowser && account.TokenId is not null) _app.Tokens.Delete(account.TokenId);
            _app.Settings.Accounts.RemoveAll(a => a.Id == account.Id);
            _app.AccountsChanged();
            Rebuild();
        };
        buttons.Children.Add(remove);
        var footer = Row((statusRow, Star), (buttons, GridLength.Auto));
        footer.Margin = new Thickness(0, 2, 0, 0);
        panel.Children.Add(footer);

        return Theme.Card(panel, new Thickness(16, 14, 16, 14));
    }

    private (string Text, bool Ok) StatusFor(AccountConfig account)
    {
        if (account.IsBrowser)
        {
            var tokens = account.TokenId is null ? null : _app.Tokens.Load(account.TokenId);
            if (tokens is null) return ("Sem login — clique em \"Entrar novamente\".", false);
            var email = string.IsNullOrEmpty(account.Email) ? "" : $"{account.Email} · ";
            return ($"{email}token válido até {tokens.ExpiresAt.ToLocalTime():dd/MM HH:mm} (renovado automaticamente)", true);
        }
        var dir = account.EffectiveConfigDir ?? AppPaths.DefaultClaudeConfigDir;
        var cred = ClaudeCodeCredentials.Read(dir, DateTimeOffset.UtcNow);
        return cred.Status switch
        {
            CredentialStatus.Ok => ($"Credencial encontrada em {dir}", true),
            CredentialStatus.Expired => ($"Credencial expirada em {dir} — abra o Claude Code nessa conta para renovar.", false),
            CredentialStatus.Invalid => ($"Arquivo de credencial inválido em {dir}.", false),
            _ => ($"Nenhuma credencial em {dir} — faça login no Claude Code.", false),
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
