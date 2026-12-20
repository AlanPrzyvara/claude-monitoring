using System.Globalization;
using ClaudeMonitoring.App.Services;
using ClaudeMonitoring.Core.Sheets;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Windows.ApplicationModel.DataTransfer;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Google Sheets" section: setup steps, script copy, Web App URL, test, options and sync status.</summary>
public sealed partial class SheetsPage : UserControl
{
    private readonly App _app;
    private readonly SheetsService? _sheets;
    private readonly TextBox _url = new() { PlaceholderText = "https://script.google.com/macros/s/…/exec", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _testResult = Theme.Text("", "CaptionTextStyle");
    private readonly ToggleSwitch _enabled = new() { OnContent = "Ativada", OffContent = "Desativada", MinWidth = 0 };
    private readonly CalendarDatePicker _start = new() { DateFormat = "{day.integer}/{month.integer}/{year.full}", CornerRadius = new CornerRadius(6) };
    private readonly TextBox _pattern = new() { Width = 120 };
    private readonly TextBlock _patternPreview = Theme.Text("", "CaptionTextStyle");
    private readonly TextBlock _status = Theme.Text("", "BodyTextStyle");
    private readonly TextBlock _statusDetail = Theme.Text("", "CaptionTextStyle");
    private readonly TextBlock _copied = Theme.Text("", "CaptionTextStyle");
    private bool _loading;

    public SheetsPage(App app)
    {
        _app = app;
        _sheets = app.Sheets;
        _url.Style = Theme.Style("FieldTextBoxStyle");
        _pattern.Style = Theme.Style("FieldTextBoxStyle");
        _testResult.TextWrapping = TextWrapping.Wrap;
        _statusDetail.TextWrapping = TextWrapping.Wrap;
        var root = new StackPanel { Spacing = 12 };
        root.Children.Add(AccountsWindow.Note("Sincroniza as notas da Planilha com a sua planilha do Google Sheets, nos dois sentidos. " +
                                              "Linhas azuis = notas normais, vermelhas = extras, verdes = extras de fim de semana (100%); \"noturno\" na coluna E = extra noturno."));
        if (_sheets is null)
        {
            root.Children.Add(AccountsWindow.Note("Indisponível: o banco de dados de notas não abriu (veja app.log)."));
            Content = root;
            return;
        }

        // ---- setup ----
        root.Children.Add(AccountsWindow.Header("Configurar (uma vez)"));
        var steps = new StackPanel { Spacing = 8 };
        string[] lines =
        [
            "Clique em \"Copiar script\" abaixo.",
            "Abra a sua planilha no Google Sheets › Extensões › Apps Script.",
            "Apague o conteúdo do arquivo Code.gs, cole o script e salve.",
            "Implantar › Nova implantação › tipo \"App da Web\". Executar como: Eu · Quem pode acessar: Qualquer pessoa › Implantar (autorize o acesso).",
            "Copie a URL do App da Web (termina em /exec), cole no campo abaixo e clique em \"Testar conexão\".",
        ];
        for (var i = 0; i < lines.Length; i++)
        {
            var g = new Grid { ColumnSpacing = 10 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = Theme.AccentSoft,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = (i + 1).ToString(CultureInfo.InvariantCulture), FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Get<Microsoft.UI.Xaml.Media.Brush>("AccentTextBrush") },
            });
            var t = AccountsWindow.Note(lines[i]);
            t.Foreground = Theme.TextPrimary;
            Grid.SetColumn(t, 1);
            g.Children.Add(t);
            steps.Children.Add(g);
        }
        var copyRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var copy = new Button { Content = "Copiar script", Style = Theme.Style("PrimaryButtonStyle") };
        copy.Click += (_, _) => CopyScript();
        copyRow.Children.Add(copy);
        var newToken = new Button { Content = "Gerar novo token", Style = Theme.Style("SubtleButtonStyle"), Padding = new Thickness(10, 6, 10, 6) };
        ToolTipService.SetToolTip(newToken, "Invalida o script já implantado: copie e implante de novo depois.");
        newToken.Click += async (_, _) =>
        {
            if (!await _app.ConfirmAsync(null, "Gerar novo token", "O script já implantado deixará de funcionar até você colar o novo script e criar uma nova versão da implantação. Continuar?", "Gerar")) return;
            _sheets.NewToken();
            CopyScript();
        };
        copyRow.Children.Add(newToken);
        _copied.VerticalAlignment = VerticalAlignment.Center;
        _copied.Foreground = Theme.Success;
        copyRow.Children.Add(_copied);
        steps.Children.Add(copyRow);

        var urlRow = new Grid { ColumnSpacing = 8 };
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        urlRow.Children.Add(_url);
        var test = new Button { Content = "Testar conexão", Style = Theme.Style("SecondaryButtonStyle") };
        test.Click += async (_, _) => await TestAsync(test);
        Grid.SetColumn(test, 1);
        urlRow.Children.Add(test);
        steps.Children.Add(AccountsWindow.Note(
            "Opcional — importação rápida (a primeira sincronização de um mês leva segundos em vez de minutos): no editor do Apps Script, " +
            "em Serviços clique em + › \"Google Sheets API\" › Adicionar e salve. Depois Implantar › Gerenciar implantações › Editar (lápis) › " +
            "Versão: Nova versão › Implantar (autorize se pedir). A URL não muda; \"Testar conexão\" mostra \"Importação rápida: ativada\"."));
        steps.Children.Add(Theme.Text("URL do App da Web", "CaptionTextStyle"));
        steps.Children.Add(urlRow);
        steps.Children.Add(_testResult);
        var security = AccountsWindow.Note("A URL + o token dão acesso de escrita à planilha: não compartilhe. Eles ficam guardados criptografados neste computador.");
        security.Foreground = Theme.Warning;
        steps.Children.Add(security);
        root.Children.Add(Theme.Card(steps, new Thickness(16, 14, 16, 16)));

        // ---- options ----
        root.Children.Add(AccountsWindow.Header("Opções"));
        var opts = new StackPanel { Spacing = 12 };
        opts.Children.Add(Row("Sincronização", _enabled));
        opts.Children.Add(Row("Sincronizar a partir de", _start));
        var patternRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        patternRow.Children.Add(_pattern);
        _patternPreview.VerticalAlignment = VerticalAlignment.Center;
        patternRow.Children.Add(_patternPreview);
        opts.Children.Add(Row("Nome das abas", patternRow));
        opts.Children.Add(AccountsWindow.Note("Notas novas vão sempre para a aba do mês mais recente. Abas de meses anteriores à data inicial e notas anteriores a ela nunca são alteradas. " +
                                              "Se a mesma nota mudar nos dois lados, a versão da planilha vence."));
        root.Children.Add(Theme.Card(opts, new Thickness(16, 14, 16, 16)));

        // ---- status ----
        root.Children.Add(AccountsWindow.Header("Status"));
        var st = new StackPanel { Spacing = 8 };
        st.Children.Add(_status);
        st.Children.Add(_statusDetail);
        var now = new Button { Content = "Sincronizar agora", Style = Theme.Style("SecondaryButtonStyle"), HorizontalAlignment = HorizontalAlignment.Left };
        now.Click += async (_, _) => await _sheets.SyncAsync(manual: true);
        st.Children.Add(now);
        root.Children.Add(Theme.Card(st, new Thickness(16, 14, 16, 16)));

        Content = root;
        Load();
        _url.LostFocus += (_, _) => SaveUrl();
        _enabled.Toggled += (_, _) =>
        {
            if (_loading) return;
            _app.Settings.Sheets.Enabled = _enabled.IsOn;
            Changed();
        };
        _start.DateChanged += (_, _) =>
        {
            if (_loading || _start.Date is null) return;
            _app.Settings.Sheets.StartDate = _start.Date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Changed();
        };
        _pattern.TextChanged += (_, _) => UpdatePatternPreview();
        _pattern.LostFocus += (_, _) =>
        {
            var p = new TabNamePattern(_pattern.Text);
            if (!p.IsValid)
            {
                _pattern.Text = _app.Settings.Sheets.TabPattern;
                return;
            }
            if (p.Pattern == _app.Settings.Sheets.TabPattern) return;
            _app.Settings.Sheets.TabPattern = p.Pattern;
            Changed();
        };
        // subscribed only while shown, so a closed settings window is not kept alive by the app
        Loaded += (_, _) =>
        {
            _sheets.StatusChanged += OnStatusChanged;
            RefreshStatus();
        };
        Unloaded += (_, _) => _sheets.StatusChanged -= OnStatusChanged;
        RefreshStatus();
    }

    private void OnStatusChanged() => DispatcherQueue?.TryEnqueue(RefreshStatus);

    private static Grid Row(string label, UIElement content)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = Theme.Text(label);
        l.FontSize = 13;
        l.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(l);
        Grid.SetColumn((FrameworkElement)content, 1);
        g.Children.Add(content);
        return g;
    }

    private void Load()
    {
        _loading = true;
        var s = _app.Settings.Sheets;
        _url.Text = _sheets!.Url;
        _enabled.IsOn = s.Enabled;
        _start.Date = new DateTimeOffset(s.Start);
        _pattern.Text = s.TabPattern;
        UpdatePatternPreview();
        _loading = false;
    }

    private void UpdatePatternPreview()
    {
        var p = new TabNamePattern(_pattern.Text);
        var s = _app.Settings.Sheets.Start;
        _patternPreview.Text = p.IsValid
            ? $"ex.: {p.Format(s.Year, s.Month)}, {p.Format(s.AddMonths(1).Year, s.AddMonths(1).Month)} (MMM = Jan…Dez, MM = 01…12, yy/yyyy = ano)"
            : "precisa de mês (MMM ou MM) e ano (yy ou yyyy)";
        _patternPreview.Foreground = p.IsValid ? Theme.TextSecondary : Theme.Warning;
    }

    private void Changed()
    {
        _app.SaveSettings();
        _sheets?.SettingsChanged();
        UpdatePatternPreview();
    }

    private void SaveUrl()
    {
        var url = _url.Text.Trim();
        if (url == _sheets!.Url) return;
        _sheets.SaveSecret(url, _sheets.Token);
        _sheets.SettingsChanged();
    }

    private void CopyScript()
    {
        var package = new DataPackage();
        package.SetText(_sheets!.ScriptSource());
        Clipboard.SetContent(package);
        _copied.Text = "✓ Script copiado — cole no Apps Script.";
    }

    private async Task TestAsync(Button button)
    {
        button.IsEnabled = false;
        _testResult.Text = "Testando…";
        _testResult.Foreground = Theme.TextSecondary;
        try
        {
            SaveUrl();
            var result = await _sheets!.TestAsync(_url.Text);
            _testResult.Text = result;
            _testResult.Foreground = result.StartsWith('✓') ? Theme.Success : Theme.Warning;
            if (result.StartsWith('✓') && !_app.Settings.Sheets.Enabled)
            {
                _testResult.Text += "\nAtive a sincronização em Opções quando quiser começar.";
            }
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private void RefreshStatus()
    {
        var s = _sheets!;
        var (text, kind) = s.Summary();
        _status.Text = text;
        _status.Foreground = kind switch { "ok" => Theme.Success, "error" => Theme.Warning, _ => Theme.TextPrimary };
        var parts = new List<string>
        {
            "Último sync: " + (s.LastSync is { } t ? t.ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture) : "nunca"),
            $"Aguardando envio: {s.Pending}",
            $"Conflitos resolvidos (planilha venceu): {s.ConflictsResolved}",
        };
        if (s.MostRecentTab is not null) parts.Add($"Aba de destino: {s.MostRecentTab}");
        if (s.LastError is not null) parts.Add("Erro: " + s.LastError);
        if (s.Offline) parts.Add("Sem conexão: as alterações ficam salvas no app" + (s.NextAttempt is { } at ? $" · nova tentativa às {at:HH:mm:ss}" : ""));
        if (s.LastResult is { } r && r.Changes > 0)
            parts.Add($"Última rodada: {r.CreatedRemote + r.Pushed} enviada(s), {r.CreatedLocal + r.Pulled} recebida(s), {r.DeletedRemote + r.DeletedLocal} removida(s)");
        _statusDetail.Text = string.Join("  ·  ", parts);
    }
}
