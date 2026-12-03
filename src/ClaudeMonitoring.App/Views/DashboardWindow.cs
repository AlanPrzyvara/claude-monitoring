using ClaudeMonitoring.Core.Accounts;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace ClaudeMonitoring.App.Views;

/// <summary>
/// Large, resizable "Dashboard" window: Visão geral, Horas, Notas, Planilha (left navigation) and Configurações.
/// Reuses the same views/services as the widget; remembers its size and position.
/// </summary>
public sealed partial class DashboardWindow : Window
{
    private readonly App _app;
    private readonly NavigationView _nav;
    private readonly ScrollViewer _scroller = new() { Padding = new Thickness(28, 8, 28, 28), HorizontalScrollMode = ScrollMode.Disabled };
    private readonly Grid _fullHost = new() { Padding = new Thickness(28, 8, 28, 20) };
    private readonly TextBlock _pageTitle;
    private readonly Dictionary<string, Func<UIElement>> _factories = [];
    private readonly Dictionary<string, UIElement> _pages = [];

    public DashboardWindow(App app)
    {
        _app = app;
        var root = WindowChrome.Apply(this, "Claude Monitoring — Painel");
        if (_app.Settings.Appearance.Backdrop == AppearanceSettings.Acrylic && Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }
        RestoreBounds();

        _nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = true,
            OpenPaneLength = 220,
            CompactModeThresholdWidth = 640,
            ExpandedModeThresholdWidth = 960,
            IsPaneToggleButtonVisible = true,
        };
        _nav.Resources["NavigationViewContentBackground"] = Theme.Transparent;
        _nav.Resources["NavigationViewContentGridBorderBrush"] = Theme.Transparent;
        _nav.Resources["NavigationViewExpandedPaneBackground"] = Theme.Transparent;
        _nav.Resources["NavigationViewDefaultPaneBackground"] = Theme.Transparent;
        _nav.MenuItems.Add(Item("Visão geral", "\uF0E2", "overview"));
        _nav.MenuItems.Add(Item("Horas", "\uE823", "hours"));
        _nav.MenuItems.Add(Item("Notas", "\uE70B", "notes"));
        _nav.MenuItems.Add(Item("Planilha", "\uE80A", "sheet"));
        _nav.SelectionChanged += (_, e) =>
        {
            if (e.IsSettingsSelected)
            {
                _app.OpenSettingsWindow("appearance");
                // keep the current page selected
                DispatcherQueue.TryEnqueue(() => Select(_current));
                return;
            }
            if (e.SelectedItem is NavigationViewItem { Tag: string tag }) Show(tag);
        };
        if (_nav.SettingsItem is NavigationViewItem settings) settings.Content = "Configurações";

        _pageTitle = Theme.Text("", "DisplayTextStyle");
        _pageTitle.FontSize = 26;
        _pageTitle.Margin = new Thickness(28, 14, 28, 6);
        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(_pageTitle);
        Grid.SetRow(_scroller, 1);
        Grid.SetRow(_fullHost, 1);
        content.Children.Add(_scroller);
        content.Children.Add(_fullHost);
        _nav.Content = content;

        _factories["overview"] = () => new OverviewPage(_app.ViewModel, () => _app.Db, () => _app.Settings.Accounts.ToList());
        _factories["hours"] = () => _app.Hours is { } h
            ? LeftAligned(new HoursView(h, () => _app.Settings.Accounts.ToList(), width: null), 1100)
            : Unavailable();
        _factories["notes"] = () => _app.NotesStore is { } s ? LeftAligned(new NotesView(s, width: null), 860) : Unavailable();
        _factories["sheet"] = () => _app.NotesStore is { } s ? new SpreadsheetPage(s, () => WinRT.Interop.WindowNative.GetWindowHandle(this)) : Unavailable();

        Grid.SetRow(_nav, 1);
        root.Children.Add(_nav);
        Content = root;
        // static + sender: a Window's own event holding `this` is a native/managed cycle the GC never frees (whole window leaked)
        Closed += static (s, _) => ((DashboardWindow)s).SaveBounds();
        AppWindow.Changed += (_, e) =>
        {
            if (e.DidSizeChange || e.DidPositionChange) _boundsDirty = true;
        };
        Select("overview");
    }

    private bool _boundsDirty;
    private string _current = "overview";

    /// <summary>Stretches <paramref name="child"/> up to <paramref name="maxWidth"/>, keeping it left-aligned.</summary>
    private static Grid LeftAligned(FrameworkElement child, double maxWidth)
    {
        var g = new Grid { Tag = child };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = maxWidth });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.0001, GridUnitType.Star) });
        g.Children.Add(child);
        return g;
    }

    private static TextBlock Unavailable() => Theme.Text("Indisponível — o banco de dados não abriu (veja app.log).", "CaptionTextStyle");

    private static NavigationViewItem Item(string text, string glyph, string tag) =>
        new() { Content = text, Tag = tag, Icon = new FontIcon { Glyph = glyph } };

    public void Select(string tag)
    {
        foreach (var o in _nav.MenuItems)
        {
            if (o is NavigationViewItem { Tag: string t } item && t == tag)
            {
                _nav.SelectedItem = item;
                Show(tag);
                return;
            }
        }
    }

    private void Show(string tag)
    {
        _current = tag;
        _pageTitle.Text = tag switch { "hours" => "Horas", "notes" => "Notas", "sheet" => "Planilha", _ => "Visão geral" };
        if (!_pages.TryGetValue(tag, out var page))
        {
            page = _factories[tag]();
            _pages[tag] = page;
        }
        if (ReferenceEquals(page, _shown))
        {
            // already on screen: re-adding it could raise Unloaded after Loaded and drop its subscriptions
            if (page is OverviewPage o) o.ReloadChart();
            return;
        }
        _shown = page;
        // the spreadsheet manages its own scrolling (sticky header/footer)
        var full = tag == "sheet";
        _scroller.Content = null;
        _fullHost.Children.Clear();
        if (full) _fullHost.Children.Add(page);
        else _scroller.Content = page;
        _scroller.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        _fullHost.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        // each page reloads its data in Loaded (also when it comes back), so nothing is read twice here
    }

    private UIElement? _shown;

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
        Interop.NativeMethods.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private void RestoreBounds()
    {
        var b = _app.Settings.DashboardBounds;
        if (b is { Length: 4 } && b[2] >= 600 && b[3] >= 400)
        {
            var rect = new RectInt32(b[0], b[1], b[2], b[3]);
            var area = DisplayArea.GetFromRect(rect, DisplayAreaFallback.Nearest).WorkArea;
            var w = Math.Min(rect.Width, area.Width);
            var h = Math.Min(rect.Height, area.Height);
            var x = Math.Clamp(rect.X, area.X, area.X + area.Width - w);
            var y = Math.Clamp(rect.Y, area.Y, area.Y + area.Height - h);
            AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
            return;
        }
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var dpi = GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var work = DisplayArea.Primary.WorkArea;
        var size = new SizeInt32((int)Math.Min(1180 * scale, work.Width * 0.9), (int)Math.Min(820 * scale, work.Height * 0.9));
        AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - size.Width) / 2, work.Y + (work.Height - size.Height) / 2, size.Width, size.Height));
    }

    private void SaveBounds()
    {
        if (!_boundsDirty) return;
        if (AppWindow.Presenter is OverlappedPresenter { State: not OverlappedPresenterState.Restored }) return;
        var p = AppWindow.Position;
        var s = AppWindow.Size;
        _app.Settings.DashboardBounds = [p.X, p.Y, s.Width, s.Height];
        _app.SaveSettings();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
