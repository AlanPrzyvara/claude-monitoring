using System.Diagnostics;
using ClaudeMonitoring.App.Services;
using ClaudeMonitoring.App.ViewModels;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Auth;
using ClaudeMonitoring.Core.Usage;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClaudeMonitoring.App;

public partial class App : Application
{
    private DispatcherQueue? _dispatcher;
    private SettingsStore? _settingsStore;
    private UsageClient? _usageClient;
    private OAuthClient? _oauth;
    private UsageService? _usage;
    private TrayService? _tray;
    private MainWindow? _window;
    private bool _exiting;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Error("unhandled UI exception", e.Exception);
            e.Handled = true;
        };
    }

    public static new App? Current => Application.Current as App;

    public AppSettings Settings { get; private set; } = AppSettings.CreateDefault();
    public TokenStore Tokens { get; } = new();
    public OAuthClient OAuth => _oauth!;
    public UsageClient UsageClient => _usageClient!;
    public MainViewModel ViewModel { get; } = new();

    /// <summary>Auto-update (Velopack/GitHub); inactive outside an installed copy.</summary>
    public UpdateService? Updates { get; private set; }

    /// <summary>Google Sheets sync (null when the notes database is unavailable).</summary>
    public SheetsService? Sheets { get; private set; }
    public DispatcherQueue Dispatcher => _dispatcher!;

    private readonly Stopwatch _startup = new();

    /// <summary>Logs how long the startup step that just ended took ("startup: &lt;step&gt; &lt;ms&gt;", see Diagnóstico).</summary>
    private void StartupStep(string step)
    {
        Log.Info($"startup: {step} {_startup.ElapsedMilliseconds}");
        _startup.Restart();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _startup.Start();
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        AppPaths.EnsureDataDir();
        _settingsStore = new SettingsStore();
        Settings = _settingsStore.Load();
        InstallMaintenance.RepairPaths(Settings);
        StartupStep("settings");

        _usageClient = new UsageClient(DemoUsageHandler.Enabled ? new DemoUsageHandler() : null);
        _oauth = new OAuthClient();
        var browserTokens = new BrowserTokenProvider(Tokens, _oauth);
        _usage = new UsageService(() => Settings.Accounts.ToList(), _usageClient, browserTokens);
        _usage.StateChanged += (id, state) => _dispatcher.TryEnqueue(() => OnAccountState(id, state));
        // subscribed first so the forecast (cards, alerts) already sees this reading
        _usage.UsageFetched += (account, data) => ViewModel.History.Add(account.Id, DateTimeOffset.UtcNow, data);

        ViewModel.SyncAccounts(Settings.Accounts, id => _usage.GetState(id));
        StartupStep("usage service");

        Services.AppearanceService.ApplyResources(Settings.Appearance);
        _window = new MainWindow(ViewModel, Settings, SaveSettings, OnRefreshRequested);
        StartupStep("main window");
        _window.ShownChanged += visible => _tray?.SetWindowVisible(visible);
        _window.OpenSettings = () => OpenSettingsWindow("appearance");
        _window.OpenDashboard = () => OpenDashboard();

        _tray = new TrayService(new TrayActions
        {
            ToggleWindow = () => _window.ToggleWindow(),
            RefreshNow = () => _ = _usage.RefreshAllAsync(ignoreBackoff: true),
            ResetSize = () =>
            {
                _window.ResetZoom();
                if (!_window.IsShown) _window.ShowWindow();
            },
            OpenAccounts = OpenAccountsWindow,
            OpenDashboard = () => OpenDashboard(),
            ToggleHours = ToggleHoursTracking,
            TestNotification = SendTestNotification,
            Exit = ExitApp,
        });
        StartupStep("tray");

        OnServicesStarting();
        // every UsageFetched handler is subscribed now (history, database, alerts): poll without waiting for the rest
        _usage.Start();
        StartShortcuts(); // after notifications registration: a failed shortcut shows a toast
        StartupStep("shortcuts");

        if (Settings.WindowVisible) _window.ShowWindow(activate: true);
        _tray.SetWindowVisible(_window.IsShown);
        UpdateTray();
        StartupStep("show window");

        // network services wait until the window has painted
        _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_exiting) return;
            StartUpdates();
            if (NotesStore is { } notes)
            {
                Sheets = new SheetsService(notes, Settings);
                Sheets.Start();
            }
            StartupStep("updates + sheets (deferred)");
        });
    }

    /// <summary>Extension point for optional services (hours, notifications, notes).</summary>
    partial void OnServicesStartingCore();

    private void OnServicesStarting() => OnServicesStartingCore();

    public void SaveSettings() => _settingsStore?.Save(Settings);

    private bool _updateNotified;

    private void StartUpdates()
    {
        Updates = new UpdateService();
        Updates.Changed += () => _dispatcher?.TryEnqueue(() =>
        {
            var ready = Updates.ReadyVersion;
            _window?.SetUpdateAvailable(ready);
            if (ready is not null && !_updateNotified)
            {
                _updateNotified = true;
                ShowNotification("Atualização disponível", $"A versão {ready} foi baixada. Clique em “Atualizar” no monitor para reiniciar.");
            }
        });
        Updates.Start();
    }

    /// <summary>Installs the downloaded update and restarts.</summary>
    public void ApplyUpdate()
    {
        FlushNotes();
        Updates?.ApplyAndRestart();
    }

    private DispatcherQueueTimer? _appearanceSave;

    /// <summary>Re-applies <see cref="AppSettings.Appearance"/> everywhere (live) and saves shortly after.</summary>
    public void AppearanceChanged()
    {
        Settings.Appearance.Normalize();
        Services.AppearanceService.ApplyResources(Settings.Appearance);
        _window?.ApplyAppearance();
        if (_appearanceSave is null)
        {
            _appearanceSave = _dispatcher!.CreateTimer();
            _appearanceSave.Interval = TimeSpan.FromMilliseconds(400);
            _appearanceSave.IsRepeating = false;
            _appearanceSave.Tick += (_, _) => SaveSettings();
        }
        _appearanceSave.Stop();
        _appearanceSave.Start();
    }

    /// <summary>Called when a second instance is launched: bring the window up.</summary>
    public void OnRedirectedActivation() => _dispatcher?.TryEnqueue(() => _window?.ShowWindow());

    public void BringToFront() => _window?.ShowWindow();

    /// <summary>Saves and applies <see cref="AppSettings.HideInFullscreen"/> (live).</summary>
    public void FullscreenSettingChanged()
    {
        SaveSettings();
        _window?.ApplyFullscreenSetting();
    }

    private void OnRefreshRequested(string? accountId) => _ = _usage?.RefreshAllAsync(ignoreBackoff: true);

    public void RefreshNow() => _ = _usage?.RefreshAllAsync(ignoreBackoff: true);

    /// <summary>Re-applies the account list after the accounts window changed it.</summary>
    public void AccountsChanged()
    {
        SaveSettings();
        _usage?.Prune(Settings.Accounts.Select(a => a.Id));
        ViewModel.SyncAccounts(Settings.Accounts, id => _usage!.GetState(id));
        UpdateTray();
        OnAccountsChangedCore();
        RefreshNow();
    }

    partial void OnAccountsChangedCore();

    private void OnAccountState(string id, AccountState state)
    {
        ViewModel.ApplyState(id, state);
        UpdateTray();
    }

    private void UpdateTray()
    {
        if (_tray is null) return;
        var acc = ViewModel.TrayAccount;
        if (acc is null || !acc.State.HasUsage)
        {
            var status = ViewModel.Accounts.FirstOrDefault()?.StatusText ?? "";
            _tray.Update(null, null, false, string.IsNullOrEmpty(status) ? "Claude Monitoring" : $"Claude Monitoring — {status}");
            return;
        }
        var u = acc.State.Usage!;
        var prefix = ViewModel.Accounts.Count > 1 ? acc.Label + ": " : "";
        var stale = acc.State.Stale ? " (sem conexão)" : "";
        _tray.Update(u.SessionPercent, u.WeeklyPercent, acc.State.Stale, $"{prefix}Sessão {u.SessionPercent}% · Semana {u.WeeklyPercent}%{stale}");
    }

    private void OpenAccountsWindow() => OpenSettingsWindow("accounts");

    private void ToggleHoursTracking() => ToggleHoursTrackingCore();

    partial void ToggleHoursTrackingCore();

    private void SendTestNotification() => SendTestNotificationCore();

    partial void SendTestNotificationCore();

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        OnExitingCore();
        try
        {
            _usage?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            Log.Error("usage dispose", ex);
        }
        _usageClient?.Dispose();
        _oauth?.Dispose();
        StopShortcuts();
        Sheets?.Dispose();
        Updates?.ApplyOnExit();
        Updates?.Dispose();
        _tray?.Dispose();
        _window?.CloseForExit();
        Exit();
    }

    partial void OnExitingCore();

    /// <summary>Shows a confirmation in a standalone window (the floating window is too small for dialogs).</summary>
    public Task<bool> ConfirmAsync(XamlRoot? root, string title, string message, string primary, string? close = "Cancelar") =>
        Views.MessageWindow.ShowAsync(title, message, primary, close);
}
