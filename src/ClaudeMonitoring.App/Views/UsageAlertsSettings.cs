using ClaudeMonitoring.Core.Alerts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClaudeMonitoring.App.Views;

/// <summary>
/// Configurações › Geral › Notificações: which usage percentages notify and the optional forecast alert.
/// Lives under the "Avisos de uso" master switch (disabled while it is off).
/// </summary>
public sealed partial class UsageAlertsSettings : StackPanel
{
    private readonly App _app;
    private readonly List<(int Percent, CheckBox Box)> _thresholds = [];
    private readonly ToggleSwitch _forecast = new() { OnContent = "Ligado", OffContent = "Desligado", MinWidth = 0 };
    private bool _loading;

    public UsageAlertsSettings(App app)
    {
        _app = app;
        Spacing = 12;

        var limits = new StackPanel { Spacing = 6 };
        limits.Children.Add(Theme.Text("Avisar ao chegar em", "BodyStrongTextStyle"));
        var caption = Theme.Text("Cada porcentagem avisa uma vez por janela, na sessão e na semana.", "CaptionTextStyle");
        caption.TextWrapping = TextWrapping.Wrap;
        limits.Children.Add(caption);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var pct in AlertLogic.AvailableThresholds)
        {
            var box = new CheckBox { Content = $"{pct}%", MinWidth = 0, Padding = new Thickness(6, 5, 10, 0), Tag = pct };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, $"Avisar em {pct}%");
            box.Checked += OnThresholdChanged;
            box.Unchecked += OnThresholdChanged;
            _thresholds.Add((pct, box));
            row.Children.Add(box);
        }
        limits.Children.Add(row);
        Children.Add(limits);

        var forecast = new Grid { ColumnSpacing = 12 };
        forecast.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        forecast.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Theme.Text("Aviso de previsão", "BodyStrongTextStyle"));
        var fc = Theme.Text("Avisa uma vez por sessão quando, no ritmo atual, a sessão vai chegar a 100% em menos de 30 minutos.", "CaptionTextStyle");
        fc.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(fc);
        forecast.Children.Add(text);
        Grid.SetColumn(_forecast, 1);
        forecast.Children.Add(_forecast);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_forecast, "Aviso de previsão");
        _forecast.Toggled += OnForecastToggled;
        Children.Add(forecast);

        Loaded += OnLoaded;
        Load();
    }

    /// <summary>Follows the "Avisos de uso" master switch.</summary>
    public void SetMasterEnabled(bool on)
    {
        foreach (var (_, box) in _thresholds) box.IsEnabled = on;
        _forecast.IsEnabled = on;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => ((UsageAlertsSettings)sender).Load();

    // Handlers are static and reach the panel through the sender's parents (never capture elements in their own handlers).
    private static UsageAlertsSettings? Owner(object sender)
    {
        var d = sender as FrameworkElement;
        while (d is not null and not UsageAlertsSettings) d = d.Parent as FrameworkElement;
        return d as UsageAlertsSettings;
    }

    private static void OnThresholdChanged(object sender, RoutedEventArgs e)
    {
        if (Owner(sender) is not { _loading: false } owner) return;
        // a new list (never mutated in place): the alert code reads it on a background thread
        owner._app.Settings.AlertThresholds = owner._thresholds.Where(t => t.Box.IsChecked == true).Select(t => t.Percent).ToList();
        owner._app.SaveSettings();
    }

    private static void OnForecastToggled(object sender, RoutedEventArgs e)
    {
        if (Owner(sender) is not { _loading: false } owner) return;
        owner._app.Settings.ForecastAlertEnabled = ((ToggleSwitch)sender).IsOn;
        owner._app.SaveSettings();
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var on = _app.Settings.AlertThresholds;
            foreach (var (pct, box) in _thresholds) box.IsChecked = on.Contains(pct);
            _forecast.IsOn = _app.Settings.ForecastAlertEnabled;
            SetMasterEnabled(_app.Settings.NotificationsEnabled);
        }
        finally
        {
            _loading = false;
        }
    }
}
