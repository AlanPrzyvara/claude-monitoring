using System.Diagnostics;
using System.Globalization;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Dados" section of the settings window: data folder, automatic backup, backup list and restore.</summary>
public sealed partial class DataPage : UserControl
{
    private static readonly int[] KeepOptions = [3, 7, 14, 30];

    private readonly App _app;
    private readonly ToggleSwitch _auto = GeneralPage.NewSwitch();
    private readonly List<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton> _keep;
    private readonly StackPanel _list = new() { Spacing = 0 };
    private readonly TextBlock _status = Theme.Text("", "CaptionTextStyle");
    private readonly Button _now;
    private bool _loading;

    public DataPage(App app)
    {
        _app = app;
        var root = new StackPanel { Spacing = 12 };

        root.Children.Add(AccountsWindow.Header("Pasta de dados"));
        var folder = new StackPanel { Spacing = 10 };
        folder.Children.Add(AccountsWindow.Note(
            $"Suas notas, horas, histórico de uso e configurações ficam em {AppPaths.DataDir}. Desinstalar o app (Configurações do Windows › Aplicativos) não apaga essa pasta."));
        var openData = new Button { Content = "Abrir pasta de dados", Style = Theme.Style("SecondaryButtonStyle") };
        openData.Click += (_, _) => OpenFolder(AppPaths.DataDir);
        folder.Children.Add(openData);
        root.Children.Add(Theme.Card(folder, new Thickness(16, 14, 16, 16)));

        root.Children.Add(AccountsWindow.Header("Backup"));
        var backup = new StackPanel { Spacing = 12 };
        backup.Children.Add(GeneralPage.SwitchRow("Backup automático diário",
            "Uma vez por dia o app copia o banco (notas, horas e histórico de uso) para a pasta backups. Leva menos de um segundo e roda em segundo plano.",
            _auto));
        var keepRow = new StackPanel { Spacing = 6 };
        keepRow.Children.Add(Theme.Text("Manter os últimos", "BodyStrongTextStyle"));
        var (track, items) = Theme.Segmented(KeepOptions.Select(k => $"{k} dias").ToArray(), 1, OnKeepSelected, stretch: false);
        _keep = items;
        keepRow.Children.Add(track);
        keepRow.Children.Add(AccountsWindow.Note("Backups automáticos mais antigos são apagados. Backups manuais nunca são apagados sozinhos."));
        backup.Children.Add(keepRow);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _now = new Button { Content = "Fazer backup agora", Style = Theme.Style("PrimaryButtonStyle") };
        _now.Click += async (sender, _) => await BackupNowAsync((Button)sender);
        buttons.Children.Add(_now);
        var openBackups = new Button { Content = "Abrir pasta de backups", Style = Theme.Style("SecondaryButtonStyle") };
        openBackups.Click += (_, _) => OpenFolder(_app.Backups.Dir);
        buttons.Children.Add(openBackups);
        backup.Children.Add(buttons);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Visibility = Visibility.Collapsed;
        backup.Children.Add(_status);
        root.Children.Add(Theme.Card(backup, new Thickness(16, 14, 16, 16)));

        root.Children.Add(AccountsWindow.Header("Backups salvos"));
        var saved = new StackPanel { Spacing = 10 };
        saved.Children.Add(AccountsWindow.Note(
            "Restaurar troca o banco atual pelo backup escolhido e reinicia o app. Antes da troca, o banco atual é guardado como \"antes de restaurar\", então dá para desfazer."));
        saved.Children.Add(_list);
        root.Children.Add(Theme.Card(saved, new Thickness(16, 14, 16, 16)));

        _auto.Toggled += (sender, _) =>
        {
            if (_loading || sender is not ToggleSwitch t) return;
            _app.Settings.Backup.Enabled = t.IsOn;
            _app.SaveSettings();
        };
        // subscribed only while shown, so a closed settings window is not kept alive by the app
        Loaded += (_, _) =>
        {
            _app.BackupsChanged += OnBackupsChanged;
            Load();
            RefreshList();
        };
        Unloaded += (_, _) => _app.BackupsChanged -= OnBackupsChanged;
        Content = root;
        Load();
        RefreshList();
    }

    private void OnBackupsChanged() => DispatcherQueue?.TryEnqueue(RefreshList);

    private void Load()
    {
        _loading = true;
        try
        {
            _auto.IsOn = _app.Settings.Backup.Enabled;
            var keep = _app.Settings.Backup.Keep;
            var index = Array.IndexOf(KeepOptions, keep);
            if (index < 0) index = Array.FindIndex(KeepOptions, k => k >= keep) is var i and >= 0 ? i : KeepOptions.Length - 1;
            Theme.Select(_keep, index);
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnKeepSelected(int index)
    {
        if (_loading) return;
        _app.Settings.Backup.Keep = KeepOptions[index];
        _app.SaveSettings();
        _ = Task.Run(_app.PruneBackups);
    }

    private async Task BackupNowAsync(Button button)
    {
        button.IsEnabled = false;
        try
        {
            var b = await _app.CreateBackupAsync(BackupKind.Manual);
            ShowStatus(b is null ? "Não foi possível fazer o backup agora (banco indisponível ou outro backup em andamento)." : $"Backup criado: {b.FileName} ({Diagnostics.FormatSize(b.Size)}).", b is not null);
        }
        catch (Exception ex)
        {
            Log.Error("manual backup failed", ex);
            ShowStatus("Falha no backup: " + ex.Message, false);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private void ShowStatus(string text, bool ok)
    {
        _status.Text = text;
        _status.Foreground = ok ? Theme.Success : Theme.Warning;
        _status.Visibility = Visibility.Visible;
    }

    private void RefreshList()
    {
        List<BackupInfo> backups;
        try
        {
            backups = _app.Backups.List();
        }
        catch (Exception ex)
        {
            Log.Error("backup list failed", ex);
            backups = [];
        }
        _list.Children.Clear();
        if (backups.Count == 0)
        {
            _list.Children.Add(AccountsWindow.Note("Nenhum backup ainda. O primeiro backup automático é feito alguns minutos depois de abrir o app."));
            return;
        }
        var first = true;
        foreach (var b in backups)
        {
            _list.Children.Add(Row(b, first));
            first = false;
        }
    }

    private Grid Row(BackupInfo b, bool first)
    {
        var g = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 8, 0, 8), BorderBrush = Theme.Divider, BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Theme.Text(b.CreatedAt.ToString("ddd, dd/MM/yyyy 'às' HH:mm", CultureInfo.GetCultureInfo("pt-BR")), "BodyTextStyle"));
        text.Children.Add(Theme.Text($"{Capitalize(b.KindLabel)} · {Diagnostics.FormatSize(b.Size)}", "CaptionTextStyle"));
        g.Children.Add(text);
        var restore = new Button { Content = "Restaurar", Style = Theme.Style("SecondaryButtonStyle"), Tag = b, VerticalAlignment = VerticalAlignment.Center };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(restore, "Restaurar " + b.FileName);
        restore.Click += OnRestoreClick;
        Grid.SetColumn(restore, 1);
        g.Children.Add(restore);
        return g;
    }

    private async void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: BackupInfo b }) return;
        var when = b.CreatedAt.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture);
        var message = $"O banco atual será trocado pelo backup de {when}. Notas e horas registradas depois disso deixam de aparecer " +
                      "(o banco atual fica guardado como \"antes de restaurar\"). O app vai reiniciar.";
        if (_app.Sheets?.IsActive == true)
        {
            message += "\n\nA sincronização com o Google Sheets continua ligada: o que mudou na planilha depois do backup volta para o app na próxima sincronização.";
        }
        if (!await _app.ConfirmAsync(XamlRoot, "Restaurar backup?", message, "Restaurar e reiniciar")) return;
        try
        {
            _app.RestoreAndRestart(b);
        }
        catch (Exception ex)
        {
            Log.Error("restore failed", ex);
            ShowStatus(ex.Message, false);
        }
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    internal static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("open folder failed", ex);
        }
    }
}
