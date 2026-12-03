using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Graphics;

namespace ClaudeMonitoring.App.Views;

/// <summary>Small standalone confirmation window (the floating window is too small to host a ContentDialog).</summary>
public sealed partial class MessageWindow : Window
{
    private const double DialogWidth = 480;
    private const double MaxBodyHeight = 420;

    private readonly TaskCompletionSource<bool> _result = new();

    private MessageWindow(string title, string message, string primary, string? close)
    {
        var root = WindowChrome.Apply(this, "Claude Monitoring", resizable: false);
        if (AppWindow.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = true;

        var page = new Grid { RowSpacing = 0 };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var body = new StackPanel { Spacing = 10, Padding = new Thickness(24, 6, 24, 22) };
        var heading = Theme.Text(title, "TitleTextStyle");
        heading.FontSize = 18;
        heading.FontFamily = Theme.DisplayFont;
        heading.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(heading);
        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            FontSize = 13,
            LineHeight = 20,
            FontFamily = Theme.TextFont,
            Foreground = Theme.TextSecondary,
        };
        body.Children.Add(new ScrollViewer { Content = text, MaxHeight = MaxBodyHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        page.Children.Add(body);

        // footer band with the buttons (Windows dialog convention: primary first)
        var footer = new Border
        {
            Background = Theme.Get<Microsoft.UI.Xaml.Media.Brush>("CardFillBrush"),
            BorderBrush = Theme.Divider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 16, 24, 18),
        };
        var buttons = new Grid { ColumnSpacing = 8 };
        var ok = new Button { Content = primary, Style = Theme.Style("PrimaryButtonStyle"), HorizontalAlignment = HorizontalAlignment.Stretch };
        ok.Click += (_, _) => Finish(true);
        if (close is not null)
        {
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var cancel = new Button { Content = close, Style = Theme.Style("SecondaryButtonStyle"), HorizontalAlignment = HorizontalAlignment.Stretch };
            cancel.Click += (_, _) => Finish(false);
            Grid.SetColumn(cancel, 1);
            buttons.Children.Add(cancel);
        }
        else
        {
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            ok.MinWidth = 110;
        }
        buttons.Children.Add(ok);
        footer.Child = buttons;
        Grid.SetRow(footer, 1);
        page.Children.Add(footer);

        Grid.SetRow(page, 1);
        root.Children.Add(page);
        Content = root;

        // size the window to its content
        page.Measure(new Size(DialogWidth, double.PositiveInfinity));
        var scale = GetScale();
        var height = WindowChrome.TitleBarHeight + page.DesiredSize.Height;
        AppWindow.Resize(new SizeInt32((int)Math.Ceiling(DialogWidth * scale), (int)Math.Ceiling(height * scale)));
        CenterOnScreen();
        root.Loaded += (_, _) => ok.Focus(FocusState.Programmatic);
        Closed += static (s, _) => ((MessageWindow)s)._result.TrySetResult(false); // static: see DashboardWindow
    }

    private double GetScale()
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var dpi = GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private void CenterOnScreen()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var size = AppWindow.Size;
        AppWindow.Move(new PointInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2));
    }

    private void Finish(bool value)
    {
        _result.TrySetResult(value);
        Close();
    }

    public static Task<bool> ShowAsync(string title, string message, string primary, string? close)
    {
        var w = new MessageWindow(title, message, primary, close);
        w.Activate();
        return w._result.Task;
    }
}
