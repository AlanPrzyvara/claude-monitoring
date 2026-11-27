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
using Microsoft.UI.Xaml.Media;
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

    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action<string?> _refreshRequested;
    private readonly OverlappedPresenter _presenter;
    private readonly DispatcherQueueTimer _captionTimer;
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
        NativeMethods.SetRoundedCorners(WinRT.Interop.WindowNative.GetWindowHandle(this));
        AppWindow.Resize(new SizeInt32(320, 140));

        AppWindow.Closing += OnClosing;
        ContentPanel.SizeChanged += (_, _) => ResizeToContent();
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed), false);
        RootGrid.PointerMoved += OnPointerMoved;
        RootGrid.PointerReleased += OnPointerReleased;
        RootGrid.PointerCaptureLost += (_, _) => EndDrag();
        RootGrid.PointerWheelChanged += OnPointerWheelChanged;

        _captionTimer = DispatcherQueue.CreateTimer();
        _captionTimer.Interval = TimeSpan.FromSeconds(30);
        _captionTimer.Tick += (_, _) => ViewModel.RefreshCaptions();
        _captionTimer.Start();

        UpdatePinVisual();
        Closed += (_, _) => _captionTimer.Stop();
    }

    public MainViewModel ViewModel { get; }

    public event Action<bool>? ShownChanged;

    public bool IsShown => AppWindow.IsVisible;

    /// <summary>Raised when the drawer becomes visible with the given tab ("hours"/"notes").</summary>
    public event Action<string>? DrawerShown;

    public void SetDrawerViews(UIElement hours, UIElement notes)
    {
        _hoursView = hours;
        _notesView = notes;
        if (_settings.DrawerOpen) OpenDrawer(_settings.DrawerTab);
    }

    // ---------- visibility ----------

    public void ShowWindow(bool activate = true)
    {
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
        _settings.WindowVisible = true;
        _saveSettings();
        ShownChanged?.Invoke(true);
    }

    public void HideWindow()
    {
        AppWindow.Hide();
        _settings.WindowVisible = false;
        _saveSettings();
        ShownChanged?.Invoke(false);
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
        var factor = _settings.Zoom * Scale;
        var size = new SizeInt32((int)Math.Ceiling(w * factor), (int)Math.Ceiling(h * factor));
        if (AppWindow.Size.Width != size.Width || AppWindow.Size.Height != size.Height)
        {
            var oldPos = AppWindow.Position;
            AppWindow.Resize(size);
            AppWindow.Move(ClampToWorkArea(oldPos, size));
        }
    }

    private void PlaceInitially()
    {
        _positioned = true;
        var size = AppWindow.Size;
        if (_settings.WindowX is { } x && _settings.WindowY is { } y)
        {
            AppWindow.Move(ClampToWorkArea(new PointInt32((int)x, (int)y), size));
            return;
        }
        var work = DisplayArea.Primary.WorkArea;
        var scaledMargin = (int)(EdgeMargin * Scale);
        AppWindow.Move(new PointInt32(work.X + work.Width - size.Width - scaledMargin, work.Y + scaledMargin));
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
        _saveSettings();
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
        _settings.WindowX = pos.X;
        _settings.WindowY = pos.Y;
        _saveSettings();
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
        _saveSettings();
        UpdatePinVisual();
    }

    private void UpdatePinVisual()
    {
        PinButton.Opacity = _settings.Pinned ? 1.0 : 0.35;
        ToolTipService.SetToolTip(PinButton, _settings.Pinned ? "Fixado no topo (clique para soltar)" : "Manter sempre visível");
    }

    private void OnDrawerToggleClick(object sender, RoutedEventArgs e)
    {
        if (DrawerHost.Visibility == Visibility.Visible) CloseDrawer();
        else OpenDrawer(_settings.DrawerTab);
    }

    private void OnHoursTabClick(object sender, RoutedEventArgs e) => OpenDrawer("hours");

    private void OnNotesTabClick(object sender, RoutedEventArgs e) => OpenDrawer("notes");

    private void OpenDrawer(string tab)
    {
        tab = tab == "notes" ? "notes" : "hours";
        DrawerHost.Visibility = Visibility.Visible;
        DrawerToggle.Content = "▴ Horas · Notas";
        HoursTab.IsChecked = tab == "hours";
        NotesTab.IsChecked = tab == "notes";
        DrawerContent.Content = tab == "hours" ? _hoursView : _notesView;
        _settings.DrawerOpen = true;
        _settings.DrawerTab = tab;
        _saveSettings();
        DrawerShown?.Invoke(tab);
    }

    private void CloseDrawer()
    {
        DrawerHost.Visibility = Visibility.Collapsed;
        DrawerToggle.Content = "▾ Horas · Notas";
        DrawerContent.Content = null;
        _settings.DrawerOpen = false;
        _saveSettings();
    }
}
