using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace ClaudeMonitoring.App.Views;

/// <summary>Small standalone confirmation window (the floating window is too small to host a ContentDialog).</summary>
public sealed partial class MessageWindow : Window
{
    private readonly TaskCompletionSource<bool> _result = new();

    private MessageWindow(string title, string message, string primary, string? close)
    {
        Title = title;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        AppWindow.Resize(new SizeInt32(620, 520));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsMaximizable = false;
            p.IsMinimizable = false;
            p.IsAlwaysOnTop = true;
        }

        var root = new Grid { Padding = new Thickness(20), RowSpacing = 12, Background = new SolidColorBrush(Color.FromArgb(255, 31, 31, 36)), RequestedTheme = ElementTheme.Dark };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold });
        var body = new ScrollViewer
        {
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontSize = 13 },
        };
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = primary, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        ok.Click += (_, _) => Finish(true);
        buttons.Children.Add(ok);
        if (close is not null)
        {
            var cancel = new Button { Content = close };
            cancel.Click += (_, _) => Finish(false);
            buttons.Children.Add(cancel);
        }
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);
        Content = root;
        Closed += (_, _) => _result.TrySetResult(false);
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
