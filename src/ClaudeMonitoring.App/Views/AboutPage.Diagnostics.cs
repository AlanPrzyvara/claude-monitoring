using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using ClaudeMonitoring.App.Services;
using ClaudeMonitoring.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Diagnóstico": system facts and the recent log, with a redacted report to paste into an issue.</summary>
public sealed partial class AboutPage
{
    private const int LogLines = 300;
    private readonly TextBlock _facts = Theme.Text("", "CaptionTextStyle");
    private readonly TextBox _log = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Cascadia Mono, Consolas"),
        FontSize = 11,
        Height = 240,
    };
    private readonly CheckBox _errorsOnly = new() { Content = "Só erros", MinWidth = 0 };
    private readonly TextBlock _diagStatus = Theme.Text("", "CaptionTextStyle");

    private void AddDiagnostics(StackPanel root)
    {
        root.Children.Add(AccountsWindow.Header("Diagnóstico"));
        var p = new StackPanel { Spacing = 10 };
        p.Children.Add(AccountsWindow.Note(
            "Se algo der errado, copie o diagnóstico e cole numa issue do GitHub. A pasta do seu usuário, a URL da planilha, tokens e e-mails são removidos do texto."));
        _facts.TextWrapping = TextWrapping.Wrap;
        _facts.IsTextSelectionEnabled = true;
        p.Children.Add(_facts);
        ScrollViewer.SetHorizontalScrollBarVisibility(_log, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_log, ScrollBarVisibility.Auto);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_log, "Log recente (mais novo primeiro)");
        p.Children.Add(_log);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var copy = new Button { Content = "Copiar diagnóstico", Style = Theme.Style("PrimaryButtonStyle") };
        copy.Click += (_, _) => CopyReport();
        buttons.Children.Add(copy);
        var refresh = new Button { Content = "Atualizar", Style = Theme.Style("SecondaryButtonStyle") };
        refresh.Click += (_, _) => RefreshDiagnostics();
        buttons.Children.Add(refresh);
        var openLog = new Button { Content = "Abrir log", Style = Theme.Style("SecondaryButtonStyle") };
        openLog.Click += (_, _) => OpenLog();
        buttons.Children.Add(openLog);
        _errorsOnly.VerticalAlignment = VerticalAlignment.Center;
        _errorsOnly.Margin = new Thickness(6, 0, 0, 0);
        _errorsOnly.Click += (_, _) => RefreshDiagnostics();
        buttons.Children.Add(_errorsOnly);
        p.Children.Add(buttons);
        _diagStatus.Visibility = Visibility.Collapsed;
        p.Children.Add(_diagStatus);
        root.Children.Add(Theme.Card(p, new Thickness(16, 14, 16, 16)));

        Loaded += (_, _) => RefreshDiagnostics();
    }

    private List<(string Key, string Value)> Facts()
    {
        var f = new List<(string, string)>
        {
            ("Versão", UpdateService.CurrentVersion + (_app.Updates?.IsInstalled == true ? " (instalada)" : " (execução avulsa)")),
            ("Windows", $"{RuntimeInformation.OSDescription} · {RuntimeInformation.OSArchitecture}"),
            (".NET", RuntimeInformation.FrameworkDescription),
            ("Pasta de dados", AppPaths.DataDir),
        };
        try
        {
            using var proc = Process.GetCurrentProcess();
            f.Add(("Memória", $"{Diagnostics.FormatSize(proc.WorkingSet64)} · aberto há {FormatUptime(DateTime.Now - proc.StartTime)}"));
        }
        catch (Exception)
        {
            // not essential
        }
        long dbSize = -1;
        try
        {
            dbSize = new FileInfo(AppPaths.DatabasePath).Length;
        }
        catch (IOException)
        {
        }
        var db = $"{Diagnostics.FormatSize(dbSize)}";
        if (_app.Db is { } database)
        {
            try
            {
                var c = database.TableCounts("note_entries", "intervals", "usage_samples");
                db += $" · {c["note_entries"]} anotações · {c["intervals"]} intervalos de horas · {c["usage_samples"]} leituras de uso";
            }
            catch (Exception ex)
            {
                db += " · " + ex.Message;
            }
        }
        else
        {
            db += " · indisponível";
        }
        f.Add(("Banco", db));
        try
        {
            var backups = _app.Backups.List();
            f.Add(("Backups", backups.Count == 0 ? "nenhum" + (_app.Settings.Backup.Enabled ? "" : " (automático desligado)")
                : $"{backups.Count} · último em {backups[0].CreatedAt:dd/MM HH:mm}" + (_app.Settings.Backup.Enabled ? "" : " · automático desligado")));
        }
        catch (Exception)
        {
        }
        var accounts = _app.Settings.Accounts;
        f.Add(("Contas", accounts.Count == 0 ? "nenhuma" : string.Join(", ", accounts.GroupBy(a => a.Kind).Select(g => $"{g.Count()} {KindName(g.Key)}"))));
        if (_app.Sheets is { } s)
        {
            var (text, _) = s.Summary();
            var sheets = s.IsConfigured ? text : "não configurado";
            if (s.LastSync is { } t) sheets += $" · último sync {t:dd/MM HH:mm}";
            if (s.LastError is { } e) sheets += " · erro: " + e;
            f.Add(("Google Sheets", sheets));
        }
        return f;
    }

    private static string KindName(string kind) => kind == Core.Accounts.AccountKinds.ClaudeCode ? "Claude Code" : "navegador";

    private static string FormatUptime(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}min" : $"{Math.Max(0, t.Minutes)}min";

    private List<string> LogLinesShown()
    {
        var lines = Diagnostics.LogTail(LogLines);
        return _errorsOnly.IsChecked == true ? lines.Where(Diagnostics.IsError).ToList() : lines;
    }

    private void RefreshDiagnostics()
    {
        var facts = Facts();
        _facts.Text = Diagnostics.Redact(string.Join("\n", facts.Select(x => $"{x.Key}: {x.Value}")));
        var lines = LogLinesShown();
        var errors = Diagnostics.LogTail(LogLines).Count(Diagnostics.IsError);
        _log.Text = lines.Count == 0
            ? (_errorsOnly.IsChecked == true ? "Nenhum erro no log recente." : "Log vazio.")
            : Diagnostics.Redact(string.Join("\n", Enumerable.Reverse(lines))); // newest first
        _errorsOnly.Content = errors == 0 ? "Só erros" : $"Só erros ({errors})";
    }

    private void CopyReport()
    {
        try
        {
            var report = Diagnostics.Report(Facts(), Diagnostics.LogTail(150));
            var data = new DataPackage();
            data.SetText(report);
            Clipboard.SetContent(data);
            _diagStatus.Text = "Diagnóstico copiado. Revise antes de colar em algum lugar público.";
            _diagStatus.Foreground = Theme.Success;
        }
        catch (Exception ex)
        {
            Log.Error("copy diagnostics failed", ex);
            _diagStatus.Text = "Não foi possível copiar: " + ex.Message;
            _diagStatus.Foreground = Theme.Warning;
        }
        _diagStatus.Visibility = Visibility.Visible;
    }

    private static void OpenLog()
    {
        try
        {
            if (File.Exists(AppPaths.LogPath)) Process.Start(new ProcessStartInfo(AppPaths.LogPath) { UseShellExecute = true });
            else DataPage.OpenFolder(AppPaths.DataDir);
        }
        catch (Exception ex)
        {
            Log.Error("open log failed", ex);
        }
    }
}
