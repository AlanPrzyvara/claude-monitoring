using System.Drawing;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;

namespace ClaudeMonitoring.App.Services;

public sealed class TrayActions
{
    public required Action ToggleWindow { get; init; }
    public required Action RefreshNow { get; init; }
    public required Action ResetSize { get; init; }
    public required Action OpenAccounts { get; init; }
    public required Action OpenDashboard { get; init; }
    public required Action ToggleHours { get; init; }
    public required Action TestNotification { get; init; }
    public required Action Exit { get; init; }
}

/// <summary>Notification-area icon with the recommended account's usage and the app menu.</summary>
public sealed class TrayService : IDisposable
{
    private readonly TaskbarIcon _tray;
    private readonly MenuFlyoutItem _toggleWindowItem;
    private readonly MenuFlyoutItem _hoursItem;
    private readonly ToggleMenuFlyoutItem _autostartItem;
    private Icon? _currentIcon;
    private (int? S, int? W, bool D)? _lastRender;

    public TrayService(TrayActions actions)
    {
        _toggleWindowItem = new MenuFlyoutItem { Text = "Ocultar janela", Command = new RelayCommand(actions.ToggleWindow) };
        _hoursItem = new MenuFlyoutItem { Text = "Ativar rastreamento de horas…", Command = new RelayCommand(actions.ToggleHours) };
        _autostartItem = new ToggleMenuFlyoutItem
        {
            Text = "Iniciar com o Windows",
            IsChecked = AutoStart.IsEnabled,
        };
        _autostartItem.Command = new RelayCommand(() =>
        {
            var enable = !AutoStart.IsEnabled;
            AutoStart.SetEnabled(enable);
            _autostartItem.IsChecked = AutoStart.IsEnabled;
        });

        var menu = new MenuFlyout();
        menu.Opening += (_, _) => _autostartItem.IsChecked = AutoStart.IsEnabled; // may have changed in Configurações
        menu.Items.Add(_toggleWindowItem);
        menu.Items.Add(new MenuFlyoutItem { Text = "Atualizar agora", Command = new RelayCommand(actions.RefreshNow) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Tamanho original", Command = new RelayCommand(actions.ResetSize) });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Abrir painel", Command = new RelayCommand(actions.OpenDashboard) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Contas e login…", Command = new RelayCommand(actions.OpenAccounts) });
        menu.Items.Add(_hoursItem);
        menu.Items.Add(_autostartItem);
        menu.Items.Add(new MenuFlyoutItem { Text = "Notificação de teste", Command = new RelayCommand(actions.TestNotification) });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Sair", Command = new RelayCommand(actions.Exit) });

        _tray = new TaskbarIcon
        {
            ToolTipText = "Claude Monitoring",
            ContextMenuMode = ContextMenuMode.PopupMenu,
            ContextFlyout = menu,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(actions.ToggleWindow),
            MenuActivation = PopupActivationMode.RightClick,
        };
        Update(null, null, false, "Claude Monitoring");
        _tray.ForceCreate(enablesEfficiencyMode: false);
    }

    public void Update(int? sessionPercent, int? weeklyPercent, bool stale, string tooltip)
    {
        if (_lastRender != (sessionPercent, weeklyPercent, stale))
        {
            var previous = _currentIcon;
            _currentIcon = TrayIconRenderer.Render(sessionPercent, weeklyPercent, stale);
            _tray.Icon = _currentIcon;
            TrayIconRenderer.Destroy(previous);
            _lastRender = (sessionPercent, weeklyPercent, stale);
        }
        _tray.ToolTipText = tooltip.Length > 120 ? tooltip[..120] : tooltip;
    }

    public void SetWindowVisible(bool visible) => _toggleWindowItem.Text = visible ? "Ocultar janela" : "Mostrar janela";

    public void SetHooksActive(bool active) =>
        _hoursItem.Text = active ? "Desativar rastreamento de horas…" : "Ativar rastreamento de horas…";

    public void Dispose()
    {
        _tray.Dispose();
        TrayIconRenderer.Destroy(_currentIcon);
        _currentIcon = null;
    }
}
