using ClaudeMonitoring.App.Services;
using ClaudeMonitoring.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Sobre": version, repository link, update check and diagnostics.</summary>
public sealed partial class AboutPage : UserControl
{
    private readonly App _app;
    private readonly TextBlock _status = Theme.Text("", "CaptionTextStyle");
    private readonly Button _check;
    private readonly Button _apply;

    public AboutPage(App app)
    {
        _app = app;
        var root = new StackPanel { Spacing = 12 };

        var head = new Grid { ColumnSpacing = 16 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(14),
            Background = Theme.Get<Brush>("LogoBrush"),
            Child = Theme.Icon("\uEDAD", 28, new SolidColorBrush(Windows.UI.Color.FromArgb(255, 58, 26, 14))),
        });
        var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var name = Theme.Text("Claude Monitoring", "TitleTextStyle");
        name.FontSize = 18;
        info.Children.Add(name);
        info.Children.Add(Theme.Text($"Versão {UpdateService.CurrentVersion}" + (app.Updates?.IsInstalled == true ? " · instalada" : " · execução avulsa (sem instalador)"), "CaptionTextStyle"));
        var link = new HyperlinkButton { Content = "github.com/AlanPrzyvara/claude-monitoring", NavigateUri = new Uri(UpdateService.RepoUrl), Padding = new Thickness(0, 2, 0, 2) };
        info.Children.Add(link);
        Grid.SetColumn(info, 1);
        head.Children.Add(info);
        root.Children.Add(Theme.Card(head, new Thickness(18, 16, 18, 16)));

        root.Children.Add(AccountsWindow.Header("Atualizações"));
        var upd = new StackPanel { Spacing = 10 };
        upd.Children.Add(AccountsWindow.Note("O app procura novas versões nas releases do GitHub ao iniciar e a cada 6 horas, baixa em segundo plano e avisa quando é só reiniciar."));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _check = new Button { Content = "Verificar atualizações", Style = Theme.Style("SecondaryButtonStyle") };
        _check.Click += async (_, _) => await CheckAsync();
        buttons.Children.Add(_check);
        _apply = new Button { Content = "Reiniciar e atualizar", Style = Theme.Style("PrimaryButtonStyle"), Visibility = Visibility.Collapsed };
        _apply.Click += (_, _) => _app.ApplyUpdate();
        buttons.Children.Add(_apply);
        upd.Children.Add(buttons);
        _status.TextWrapping = TextWrapping.Wrap;
        upd.Children.Add(_status);
        root.Children.Add(Theme.Card(upd, new Thickness(16, 14, 16, 16)));

        AddDiagnostics(root); // AboutPage.Diagnostics.cs

        Content = root;
        // subscribed only while shown, so a closed settings window is not kept alive by the app
        Loaded += (_, _) =>
        {
            if (_app.Updates is { } u) u.Changed += OnUpdatesChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (_app.Updates is { } u) u.Changed -= OnUpdatesChanged;
        };
        Refresh();
    }

    private void OnUpdatesChanged() => DispatcherQueue?.TryEnqueue(Refresh);

    private void Refresh()
    {
        var u = _app.Updates;
        _status.Text = u?.Status ?? "";
        _status.Visibility = _status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _apply.Visibility = u?.ReadyVersion is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task CheckAsync()
    {
        if (_app.Updates is not { } u) return;
        _check.IsEnabled = false;
        try
        {
            await u.CheckAsync(manual: true);
        }
        finally
        {
            _check.IsEnabled = true;
            Refresh();
        }
    }
}
