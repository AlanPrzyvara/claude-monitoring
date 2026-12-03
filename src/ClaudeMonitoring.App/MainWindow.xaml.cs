using ClaudeMonitoring.App.Controls;
using ClaudeMonitoring.App.Interop;
using ClaudeMonitoring.App.ViewModels;
using ClaudeMonitoring.Core.Accounts;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace ClaudeMonitoring.App;

/// <summary>Borderless floating window with the usage cards and the Horas/Notas drawer.</summary>
public sealed partial class MainWindow : Window
{
    private const int EdgeMargin = 20;
    private const double DragThreshold = 4;
    private static readonly TimeSpan BackgroundRefreshDebounce = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CardRefreshDebounce = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ButtonRefreshDebounce = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ResizeDuration = TimeSpan.FromMilliseconds(190);

    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action<string?> _refreshRequested;
    private readonly OverlappedPresenter _presenter;
    private readonly DispatcherQueueTimer _captionTimer;
    private readonly DispatcherQueueTimer _zoomSaveTimer;
    private readonly Dictionary<string, DateTimeOffset> _lastCardRefresh = [];
    private DateTimeOffset _lastBackgroundRefresh = DateTimeOffset.MinValue;

    private bool _pressed;
    private bool _dragging;
    private NativeMethods.POINT _pressCursor;
    private PointInt32 _pressWindowPos;
    private object? _pressSource;
    private bool _positioned;
    private UIElement? _hoursView;
    private UIElement? _notesView;
    private bool _exiting;
    private readonly IntPtr _hwnd;
    private bool _frameRemoved;
    private readonly DispatcherQueueTimer _resizeTimer;
    private SizeInt32 _resizeFrom;
    private SizeInt32 _resizeTarget;
    private DateTime _resizeStart;
    private bool _sizedOnce;
    private Storyboard? _spin;
    private readonly DispatcherQueueTimer _refreshTimeout;
    private List<ToggleButton> _tabs = [];
    private DateTimeOffset _lastButtonRefresh = DateTimeOffset.MinValue;

    public MainWindow(MainViewModel viewModel, AppSettings settings, Action saveSettings, Action<string?> refreshRequested)
    {
        ViewModel = viewModel;
        _settings = settings;
        _saveSettings = saveSettings;
        _refreshRequested = refreshRequested;
        InitializeComponent();

        Title = "Claude Monitoring";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        AppWindow.IsShownInSwitchers = false;
        _presenter = OverlappedPresenter.Create();
        _presenter.SetBorderAndTitleBar(false, false);
        _presenter.IsResizable = false;
        _presenter.IsMaximizable = false;
        _presenter.IsMinimizable = false;
        _presenter.IsAlwaysOnTop = settings.Pinned;
        AppWindow.SetPresenter(_presenter);
        var hwnd = _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        NativeMethods.SetRoundedCorners(hwnd);
        NativeMethods.UseDarkFrame(hwnd);
        NativeMethods.SetBorderColor(hwnd, 0x2C2C33);
        AppWindow.Resize(new SizeInt32(372, 160));

        ApplyAppearance();

        var (track, tabs) = Theme.Segmented(["Horas", "Notas"], 0, i => OpenDrawer(i == 1 ? "notes" : "hours"));
        _tabs = tabs;
        TabsHost.Child = track;

        _resizeTimer = DispatcherQueue.CreateTimer();
        _resizeTimer.Interval = TimeSpan.FromMilliseconds(15);
        _resizeTimer.Tick += (_, _) => ResizeStep();
        _refreshTimeout = DispatcherQueue.CreateTimer();
        _refreshTimeout.Interval = TimeSpan.FromSeconds(20);
        _refreshTimeout.IsRepeating = false;
        _refreshTimeout.Tick += (_, _) => StopRefreshing();
        ViewModel.StateApplied += OnStateApplied;

        AppWindow.Closing += OnClosing;
        ContentPanel.SizeChanged += (_, _) => ResizeToContent();
        RootGrid.Loaded += (_, _) =>
        {
            if (RootGrid.XamlRoot is not { } root) return;
            _lastRasterScale = root.RasterizationScale;
            root.Changed += (sender, _) =>
            {
                ResizeToContent();
                OnRasterScaleChanged(sender.RasterizationScale);
            };
        };
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed), false);
        RootGrid.PointerMoved += OnPointerMoved;
        RootGrid.PointerReleased += OnPointerReleased;
        RootGrid.PointerCaptureLost += (_, _) => EndDrag();
        RootGrid.PointerWheelChanged += OnPointerWheelChanged;

        _captionTimer = DispatcherQueue.CreateTimer();
        _captionTimer.Interval = TimeSpan.FromSeconds(30);
        _captionTimer.Tick += (_, _) => ViewModel.RefreshCaptions();
        // the timers only run while the window is on screen (started by the first show)
        ShownChanged += OnShownChanged;
        _zoomSaveTimer = DispatcherQueue.CreateTimer();
        _zoomSaveTimer.Interval = TimeSpan.FromMilliseconds(600);
        _zoomSaveTimer.IsRepeating = false;
        _zoomSaveTimer.Tick += (_, _) => _saveSettings();

        UpdatePinVisual();
        UpdateStatusDot();
        ApplyCompact();
        StartDisplayWatch();
        ApplyFullscreenSetting();
        Closed += (_, _) =>
        {
            if (_zoomSaveTimer.IsRunning)
            {
                _zoomSaveTimer.Stop();
                _saveSettings();
            }
            _captionTimer.Stop();
            _resizeTimer.Stop();
            _replaceTimer?.Stop();
            StopFullscreenWatch();
        };
    }

    public MainViewModel ViewModel { get; }

    public IntPtr Hwnd => _hwnd;

    public event Action<bool>? ShownChanged;

    public bool IsShown => AppWindow.IsVisible;

    /// <summary>Raised when the drawer becomes visible with the given tab ("hours"/"notes").</summary>
    public event Action<string>? DrawerShown;

    /// <summary>Opens "Contas e login" (header gear button).</summary>
    public Action? OpenSettings { get; set; }

    /// <summary>Opens the dashboard window (header expand button).</summary>
    public Action? OpenDashboard { get; set; }

    /// <summary>Applies the backdrop, opacities and accent effects from <see cref="AppSettings.Appearance"/> (live).</summary>
    public void ApplyAppearance()
    {
        var a = _settings.Appearance;
        var tint = Services.AppearanceService.Parse(a.TintColor, Windows.UI.Color.FromArgb(255, 21, 21, 26));
        var mode = a.Backdrop;
        if (mode != AppearanceSettings.Solid && !WidgetBackdrop.IsSupported(mode)) mode = AppearanceSettings.Solid;
        if (mode == AppearanceSettings.Solid)
        {
            SystemBackdrop = null;
            RootGrid.Background = new SolidColorBrush(tint);
        }
        else
        {
            RootGrid.Background = Theme.Transparent;
            if (SystemBackdrop is WidgetBackdrop current && current.Mode == mode) current.Update(tint, a.BackgroundOpacity);
            else SystemBackdrop = new WidgetBackdrop(mode, tint, a.BackgroundOpacity);
        }
        NativeMethods.SetPerPixelAlpha(_hwnd, mode == AppearanceSettings.Transparent);
        ZoomBox.Opacity = a.ContentOpacity;
        AccentGlow.Visibility = a.AccentEffects ? Visibility.Visible : Visibility.Collapsed;
        ViewModel.AccentEffects = a.AccentEffects;
        ResizeToContent(); // the window size (zoom) is edited from the same settings page
    }

    public void SetDrawerViews(UIElement hours, UIElement notes)
    {
        _hoursView = hours;
        _notesView = notes;
        if (_settings.DrawerOpen && !_settings.Compact) OpenDrawer(_settings.DrawerTab);
    }

    // ---------- compact mode / minimize ----------

    private void OnCompactClick(object sender, RoutedEventArgs e)
    {
        _settings.Compact = !_settings.Compact;
        _saveSettings();
        ApplyCompact();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => HideWindow();

    /// <summary>Compact = only the rings and two buttons; the drawer keeps its open/closed setting for later.</summary>
    private void ApplyCompact()
    {
        var compact = _settings.Compact;
        HeaderGrid.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CardsList.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactRow.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        ContentPanel.Width = compact ? double.NaN : 372;
        if (compact)
        {
            DrawerHost.Visibility = Visibility.Collapsed;
            DrawerContent.Content = null;
        }
        else if (_settings.DrawerOpen && _hoursView is not null)
        {
            OpenDrawer(_settings.DrawerTab);
        }
    }

    // ---------- visibility ----------

    public void ShowWindow(bool activate = true)
    {
        OnUserShown();
        if (!_positioned) PlaceInitially();
        if (activate)
        {
            Activate();
            NativeMethods.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        }
        else
        {
            AppWindow.Show(false);
        }
        if (!_frameRemoved)
        {
            _frameRemoved = true;
            NativeMethods.RemoveNonClientFrame(_hwnd);
        }
        NativeMethods.SetTopmost(_hwnd, _settings.Pinned);
        _settings.WindowVisible = true;
        _saveSettings();
        ShownChanged?.Invoke(true);
    }

    public void HideWindow()
    {
        _autoHide.UserHidden(); // stays hidden when a fullscreen app ends
        AppWindow.Hide();
        _settings.WindowVisible = false;
        _saveSettings();
        ShownChanged?.Invoke(false);
    }

    private void OnShownChanged(bool shown)
    {
        if (shown)
        {
            ViewModel.RefreshCaptions();
            _captionTimer.Start();
            if (_settings.HideInFullscreen) _fullscreenPoll?.Start();
            return;
        }
        _captionTimer.Stop();
        // auto-hidden for a fullscreen app: keep polling so the window comes back when it ends
        if (!_settings.WindowVisible) _fullscreenPoll?.Stop();
    }

    public void ToggleWindow()
    {
        if (AppWindow.IsVisible) HideWindow();
        else ShowWindow();
    }

    /// <summary>Allows the window to really close (app exit).</summary>
    public void CloseForExit()
    {
        _exiting = true;
        Close();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exiting) return;
        args.Cancel = true; // closing hides to tray
        HideWindow();
    }

    // ---------- zoom / size / position ----------

    public void ResetZoom()
    {
        _settings.Zoom = 1.0;
        _saveSettings();
        ResizeToContent();
    }

    private double Scale => RootGrid.XamlRoot?.RasterizationScale ?? 1.0;

    private void ResizeToContent()
    {
        var w = ContentPanel.ActualWidth;
        var h = ContentPanel.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var zoom = _settings.Zoom;
        ZoomBox.Width = w * zoom;
        ZoomBox.Height = h * zoom;
        var factor = zoom * Scale;
        var size = new SizeInt32((int)Math.Ceiling(w * factor), (int)Math.Ceiling(h * factor));
        if (_sizedOnce && size.Width == _resizeTarget.Width && size.Height == _resizeTarget.Height) return;
        _resizeTarget = size;
        if (!_sizedOnce || !AppWindow.IsVisible)
        {
            _sizedOnce = true;
            _resizeTimer.Stop();
            ApplySize(size, clamp: true);
            return;
        }
        // grow/shrink smoothly (the content is top-left anchored, so it is never distorted)
        _resizeFrom = AppWindow.Size;
        _resizeStart = DateTime.UtcNow;
        _resizeTimer.Start();
    }

    private void ResizeStep()
    {
        var t = Math.Clamp((DateTime.UtcNow - _resizeStart) / ResizeDuration, 0, 1);
        var e = 1 - Math.Pow(1 - t, 3);
        if (t >= 1)
        {
            _resizeTimer.Stop();
            ApplySize(_resizeTarget, clamp: true);
            return;
        }
        ApplySize(new SizeInt32(
            (int)Math.Round(_resizeFrom.Width + (_resizeTarget.Width - _resizeFrom.Width) * e),
            (int)Math.Round(_resizeFrom.Height + (_resizeTarget.Height - _resizeFrom.Height) * e)), clamp: false);
    }

    private void ApplySize(SizeInt32 size, bool clamp)
    {
        var pos = AppWindow.Position;
        if (AppWindow.Size.Width != size.Width || AppWindow.Size.Height != size.Height) AppWindow.Resize(size);
        if (clamp && !_dragging)
        {
            var clamped = ClampToWorkArea(pos, size);
            if (clamped.X != pos.X || clamped.Y != pos.Y) AppWindow.Move(clamped);
        }
    }

    private static PointInt32 ClampToWorkArea(PointInt32 pos, SizeInt32 size)
    {
        var area = DisplayArea.GetFromRect(new RectInt32(pos.X, pos.Y, size.Width, size.Height), DisplayAreaFallback.Nearest);
        var work = area.WorkArea;
        var x = Math.Clamp(pos.X, work.X, Math.Max(work.X, work.X + work.Width - size.Width));
        var y = Math.Clamp(pos.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - size.Height));
        return new PointInt32(x, y);
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control)) return;
        var delta = e.GetCurrentPoint(RootGrid).Properties.MouseWheelDelta;
        var zoom = Math.Round(_settings.Zoom + (delta > 0 ? 0.1 : -0.1), 2);
        _settings.Zoom = Math.Clamp(zoom, AppSettings.MinZoom, AppSettings.MaxZoom);
        // one save after the wheel stops, not one per notch
        _zoomSaveTimer.Stop();
        _zoomSaveTimer.Start();
        ResizeToContent();
        e.Handled = true;
    }

    // ---------- drag / click ----------

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(RootGrid);
        if (!point.Properties.IsLeftButtonPressed) return;
        NativeMethods.GetCursorPos(out _pressCursor);
        _pressWindowPos = AppWindow.Position;
        _pressed = true;
        _dragging = false;
        _pressSource = e.OriginalSource;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressed) return;
        NativeMethods.GetCursorPos(out var now);
        var dx = now.X - _pressCursor.X;
        var dy = now.Y - _pressCursor.Y;
        if (!_dragging)
        {
            if (Math.Abs(dx) <= DragThreshold && Math.Abs(dy) <= DragThreshold) return;
            _dragging = true;
            RootGrid.CapturePointer(e.Pointer);
        }
        AppWindow.Move(new PointInt32(_pressWindowPos.X + dx, _pressWindowPos.Y + dy));
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressed) return;
        if (_dragging)
        {
            RootGrid.ReleasePointerCapture(e.Pointer);
            EndDrag();
            return;
        }
        _pressed = false;
        HandleClick(_pressSource as DependencyObject);
    }

    private void EndDrag()
    {
        if (!_dragging)
        {
            _pressed = false;
            return;
        }
        _dragging = false;
        _pressed = false;
        var pos = ClampToWorkArea(AppWindow.Position, AppWindow.Size);
        AppWindow.Move(pos);
        SavePlacement(pos);
    }

    private void HandleClick(DependencyObject? source)
    {
        for (var d = source; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (ReferenceEquals(d, DrawerHost)) return; // clicks inside the drawer never refresh
            if (d is Border { Tag: string accountId })
            {
                var now = DateTimeOffset.UtcNow;
                if (_lastCardRefresh.TryGetValue(accountId, out var last) && now - last < CardRefreshDebounce) return;
                _lastCardRefresh[accountId] = now;
                _refreshRequested(accountId);
                return;
            }
        }
        var t = DateTimeOffset.UtcNow;
        if (t - _lastBackgroundRefresh < BackgroundRefreshDebounce) return;
        _lastBackgroundRefresh = t;
        _refreshRequested(null);
    }

    // ---------- header buttons ----------

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        _settings.Pinned = !_settings.Pinned;
        _presenter.IsAlwaysOnTop = _settings.Pinned;
        NativeMethods.SetTopmost(_hwnd, _settings.Pinned);
        _saveSettings();
        UpdatePinVisual();
    }

    private void UpdatePinVisual()
    {
        PinFill.Visibility = _settings.Pinned ? Visibility.Visible : Visibility.Collapsed;
        PinButton.Foreground = _settings.Pinned ? Theme.Accent : Theme.TextSecondary;
        ToolTipService.SetToolTip(PinButton, _settings.Pinned ? "Fixado no topo (clique para soltar)" : "Manter sempre visível");
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastButtonRefresh < ButtonRefreshDebounce) return;
        _lastButtonRefresh = now;
        _lastBackgroundRefresh = now;
        StartRefreshing();
        _refreshRequested(null);
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings?.Invoke();

    private void OnDashboardClick(object sender, RoutedEventArgs e) => OpenDashboard?.Invoke();

    private void OnUpdateClick(object sender, RoutedEventArgs e) => App.Current?.ApplyUpdate();

    /// <summary>Shows the "Atualizar" badge when a downloaded update is ready (null hides it).</summary>
    public void SetUpdateAvailable(string? version)
    {
        UpdateButton.Visibility = version is null ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(UpdateButton, version is null ? null : $"Atualização {version} disponível — reiniciar para atualizar");
    }

    private void StartRefreshing()
    {
        if (_spin is null)
        {
            var anim = new DoubleAnimation { From = 0, To = 360, Duration = new Duration(TimeSpan.FromSeconds(0.9)), RepeatBehavior = RepeatBehavior.Forever };
            Storyboard.SetTarget(anim, RefreshRotation);
            Storyboard.SetTargetProperty(anim, "Angle");
            _spin = new Storyboard();
            _spin.Children.Add(anim);
        }
        _spin.Begin();
        UpdatedText.Text = "atualizando…";
        _refreshTimeout.Stop();
        _refreshTimeout.Start();
    }

    private void StopRefreshing()
    {
        _refreshTimeout.Stop();
        if (_spin is null) return;
        _spin.Stop();
        RefreshRotation.Angle = 0;
        UpdatedText.Text = ViewModel.LastUpdatedText;
    }

    private void OnStateApplied()
    {
        StopRefreshing();
        UpdateStatusDot();
    }

    private void UpdateStatusDot()
    {
        var accounts = ViewModel.Accounts;
        StatusDot.Fill = accounts.Any(a => a.State.HasUsage && !a.State.Stale) ? Theme.Success
            : accounts.Any(a => a.State.Stale || a.State.Status != Core.Usage.AccountStatus.Loading) ? Theme.Warning
            : Theme.TextTertiary;
    }

    private void RotateChevron(bool open)
    {
        var anim = new DoubleAnimation
        {
            To = open ? 180 : 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(220)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(anim, ChevronRotation);
        Storyboard.SetTargetProperty(anim, "Angle");
        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }

    private void OnDrawerToggleClick(object sender, RoutedEventArgs e)
    {
        if (DrawerHost.Visibility == Visibility.Visible) CloseDrawer();
        else OpenDrawer(_settings.DrawerTab);
    }

    private void OpenDrawer(string tab)
    {
        tab = tab == "notes" ? "notes" : "hours";
        if (DrawerHost.Visibility != Visibility.Visible) RotateChevron(true);
        DrawerHost.Visibility = Visibility.Visible;
        ToolTipService.SetToolTip(DrawerToggle, "Fechar horas e notas");
        Theme.Select(_tabs, tab == "notes" ? 1 : 0);
        DrawerContent.Content = tab == "hours" ? _hoursView : _notesView;
        _settings.DrawerOpen = true;
        _settings.DrawerTab = tab;
        _saveSettings();
        DrawerShown?.Invoke(tab);
    }

    private void CloseDrawer()
    {
        DrawerHost.Visibility = Visibility.Collapsed;
        RotateChevron(false);
        ToolTipService.SetToolTip(DrawerToggle, "Horas e notas");
        DrawerContent.Content = null;
        _settings.DrawerOpen = false;
        _saveSettings();
    }
}
