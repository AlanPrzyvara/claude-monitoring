using ClaudeMonitoring.App.Services;
using ClaudeMonitoring.Core.Notes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Geral" section of the settings window: start with Windows, notifications, floating window and the overtime limit.</summary>
public sealed partial class GeneralPage : UserControl
{
    private readonly App _app;
    private readonly ToggleSwitch _autostart = NewSwitch();
    private readonly ToggleSwitch _notifications = NewSwitch();
    private readonly UsageAlertsSettings _usageAlerts;
    private bool _loading;

    public GeneralPage(App app)
    {
        _app = app;
        var root = new StackPanel { Spacing = 12 };

        root.Children.Add(AccountsWindow.Header("Inicialização"));
        var start = new StackPanel { Spacing = 12 };
        start.Children.Add(SwitchRow("Iniciar com o Windows",
            "Abre o monitor automaticamente quando você entra no Windows (só para o seu usuário).", _autostart));
        root.Children.Add(Theme.Card(start, new Thickness(16, 14, 16, 16)));

        root.Children.Add(AccountsWindow.Header("Notificações"));
        var notes = new StackPanel { Spacing = 12 };
        notes.Children.Add(SwitchRow("Avisos de uso",
            "Avisa ao chegar nas porcentagens escolhidas da sessão ou da semana e quando a janela de uso renova.", _notifications));
        _usageAlerts = new UsageAlertsSettings(app); // thresholds + forecast alert (UsageAlertsSettings.cs)
        notes.Children.Add(_usageAlerts);
        root.Children.Add(Theme.Card(notes, new Thickness(16, 14, 16, 16)));

        AddFloatingWindowSection(root);
        AddExtraLimitSection(root);

        _autostart.Toggled += (_, _) =>
        {
            if (_loading) return;
            AutoStart.SetEnabled(_autostart.IsOn);
            Load(); // reflect what the registry really holds (the write can fail)
        };
        _notifications.Toggled += (_, _) =>
        {
            if (_loading) return;
            _app.Settings.NotificationsEnabled = _notifications.IsOn;
            _app.SaveSettings();
            _usageAlerts.SetMasterEnabled(_notifications.IsOn);
        };
        Loaded += (_, _) => Load(); // the tray menu can change autostart while this page is cached
        Content = root;
        Load();
    }

    // ---------- floating window ----------

    private readonly ToggleSwitch _hideInFullscreen = NewSwitch();

    private void AddFloatingWindowSection(StackPanel root)
    {
        root.Children.Add(AccountsWindow.Header("Janela flutuante"));
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(SwitchRow("Esconder quando um app estiver em tela cheia",
            "Some enquanto um jogo, vídeo ou apresentação ocupa a tela inteira do monitor onde ela está, e volta quando ele sai da tela cheia.",
            _hideInFullscreen));
        root.Children.Add(Theme.Card(panel, new Thickness(16, 14, 16, 16)));
        _hideInFullscreen.IsOn = _app.Settings.HideInFullscreen;
        _hideInFullscreen.Toggled += (sender, _) =>
        {
            if (_loading || sender is not ToggleSwitch toggle) return;
            _app.Settings.HideInFullscreen = toggle.IsOn;
            _app.FullscreenSettingChanged();
        };
    }

    // ---------- overtime limit ----------

    private readonly TextBox _extraLimit = new() { Width = 96, PlaceholderText = "sem limite", TextAlignment = TextAlignment.Right };

    private void AddExtraLimitSection(StackPanel root)
    {
        root.Children.Add(AccountsWindow.Header("Horas extras"));
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Theme.Text("Limite de horas extras por mês", "BodyStrongTextStyle"));
        var c = Theme.Text("Soma de todos os tipos de extra. Em Planilha › Exportar › Apenas extras do mês, as notas já vêm marcadas até esse limite. Vazio = sem limite.", "CaptionTextStyle");
        c.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(c);
        g.Children.Add(text);
        _extraLimit.VerticalAlignment = VerticalAlignment.Center;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_extraLimit, "Limite de horas extras por mês");
        Grid.SetColumn(_extraLimit, 1);
        g.Children.Add(_extraLimit);
        root.Children.Add(Theme.Card(g, new Thickness(16, 14, 16, 16)));
        _extraLimit.Text = NoteDurations.Format(_app.Settings.ExtraLimitMinutes is > 0 and var m ? m : null);
        _extraLimit.LostFocus += (_, _) => SaveExtraLimit();
        _extraLimit.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            SaveExtraLimit();
        };
    }

    /// <summary>"40:00", "40h", "2400" → minutes; an invalid text goes back to the stored value.</summary>
    private void SaveExtraLimit()
    {
        if (NoteDurations.TryParse(_extraLimit.Text, out var m))
        {
            _app.Settings.ExtraLimitMinutes = m ?? 0;
            _app.SaveSettings();
        }
        _extraLimit.Text = NoteDurations.Format(_app.Settings.ExtraLimitMinutes is > 0 and var v ? v : null);
    }

    internal static ToggleSwitch NewSwitch() => new() { OnContent = "Ligado", OffContent = "Desligado", MinWidth = 0 };

    internal static Grid SwitchRow(string title, string caption, ToggleSwitch toggle)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Theme.Text(title, "BodyStrongTextStyle"));
        var c = Theme.Text(caption, "CaptionTextStyle");
        c.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(c);
        g.Children.Add(text);
        Grid.SetColumn(toggle, 1);
        g.Children.Add(toggle);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, title);
        return g;
    }

    private void Load()
    {
        _loading = true;
        try
        {
            _autostart.IsOn = AutoStart.IsEnabled;
            _notifications.IsOn = _app.Settings.NotificationsEnabled;
        }
        finally
        {
            _loading = false;
        }
    }
}
