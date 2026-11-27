using ClaudeMonitoring.App.Interop;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ClaudeMonitoring.App.Views;

/// <summary>
/// Shared look for the app's regular windows (accounts, dialogs): Mica backdrop, dark caption buttons and a
/// custom title bar (app mark + title) drawn in the content.
/// </summary>
internal static class WindowChrome
{
    public const double TitleBarHeight = 40;

    /// <summary>Applies the chrome and returns the root grid; put the page content in row 1.</summary>
    public static Grid Apply(Window window, string title, bool resizable = true)
    {
        window.Title = title;
        window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        window.ExtendsContentIntoTitleBar = true;
        if (MicaController.IsSupportedSafe()) window.SystemBackdrop = new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt };

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        NativeMethods.UseDarkFrame(hwnd);

        var tb = window.AppWindow.TitleBar;
        tb.PreferredHeightOption = TitleBarHeightOption.Tall;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = Color.FromArgb(255, 235, 235, 240);
        tb.ButtonInactiveForegroundColor = Color.FromArgb(255, 120, 120, 128);
        tb.ButtonHoverBackgroundColor = Color.FromArgb(24, 255, 255, 255);
        tb.ButtonHoverForegroundColor = Colors.White;
        tb.ButtonPressedBackgroundColor = Color.FromArgb(14, 255, 255, 255);
        tb.ButtonPressedForegroundColor = Colors.White;

        if (window.AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsMaximizable = resizable;
            p.IsMinimizable = resizable;
            p.IsResizable = resizable;
        }

        var root = new Grid
        {
            RequestedTheme = ElementTheme.Dark,
            Background = MicaController.IsSupportedSafe() ? Theme.Transparent : Theme.Get<Brush>("WindowFallbackBrush"),
        };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TitleBarHeight) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var bar = new Grid { Background = Theme.Transparent, Padding = new Thickness(14, 0, 140, 0), ColumnSpacing = 10 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var mark = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(5),
            Background = Theme.Get<Brush>("LogoBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Theme.Icon("\uEDAD", 10, new SolidColorBrush(Color.FromArgb(255, 58, 26, 14))),
        };
        bar.Children.Add(mark);
        var text = Theme.Text(title, "CaptionTextStyle");
        text.FontSize = 12;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(text, 1);
        bar.Children.Add(text);
        root.Children.Add(bar);
        window.SetTitleBar(bar);
        window.Activated += (_, e) => text.Opacity = e.WindowActivationState == WindowActivationState.Deactivated ? 0.55 : 1;
        return root;
    }
}

internal static class MicaController
{
    public static bool IsSupportedSafe()
    {
        try
        {
            return Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported();
        }
        catch
        {
            return false;
        }
    }
}
