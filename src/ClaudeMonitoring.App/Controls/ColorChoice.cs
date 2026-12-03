using ClaudeMonitoring.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ClaudeMonitoring.App.Controls;

/// <summary>Row of round colour swatches plus "Personalizar…" (ColorPicker in a flyout).</summary>
public sealed partial class ColorChoice : UserControl
{
    private readonly List<(string Hex, Border Ring)> _swatches = [];
    private readonly Func<string> _current;
    private readonly Action<string> _pick;
    private readonly bool _live;
    // the custom picker's parts are fields so its handlers (named methods) capture nothing but this control
    private ColorPicker? _picker;
    private Flyout? _flyout;
    private bool _suppress;

    /// <param name="presets">(hex, name) pairs.</param>
    /// <param name="current">current colour "#RRGGBB".</param>
    /// <param name="pick">called with the chosen colour.</param>
    /// <param name="live">true: the picker applies while dragging; false: only on "Aplicar".</param>
    public ColorChoice((string Hex, string Name)[] presets, Func<string> current, Action<string> pick, bool live, double swatchSize = 20)
    {
        _current = current;
        _pick = pick;
        _live = live;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (hex, name) in presets)
        {
            var ring = new Border
            {
                Width = swatchSize + 6,
                Height = swatchSize + 6,
                CornerRadius = new CornerRadius((swatchSize + 6) / 2),
                BorderThickness = new Thickness(2),
                BorderBrush = Theme.Transparent,
                Child = new Border
                {
                    Width = swatchSize,
                    Height = swatchSize,
                    CornerRadius = new CornerRadius(swatchSize / 2),
                    Background = new SolidColorBrush(AppearanceService.Parse(hex, Color.FromArgb(255, 128, 128, 128))),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var button = new Button
            {
                Style = Theme.Style("SubtleButtonStyle"),
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius((swatchSize + 6) / 2),
                Content = ring,
            };
            ToolTipService.SetToolTip(button, name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            var value = hex;
            button.Click += (_, _) =>
            {
                _pick(value);
                Refresh();
            };
            _swatches.Add((hex, ring));
            panel.Children.Add(button);
        }
        panel.Children.Add(CustomButton(swatchSize));
        Content = panel;
        Refresh();
    }

    private Button CustomButton(double swatchSize)
    {
        var picker = _picker = new ColorPicker
        {
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
            IsColorPreviewVisible = true,
            ColorSpectrumShape = ColorSpectrumShape.Ring,
            Width = 260,
        };
        var apply = new Button { Content = "Aplicar", Style = Theme.Style("PrimaryButtonStyle"), HorizontalAlignment = HorizontalAlignment.Right };
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(picker);
        if (!_live) body.Children.Add(apply);
        var flyout = _flyout = new Flyout { Content = body, Placement = FlyoutPlacementMode.Bottom, ShouldConstrainToRootBounds = false };
        flyout.Opening += OnFlyoutOpening;
        picker.ColorChanged += OnPickerColorChanged;
        apply.Click += OnApplyClick;

        var content = new Grid { Width = swatchSize, Height = swatchSize };
        content.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(swatchSize / 2),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(255, 255, 122, 147), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(255, 242, 193, 78), Offset = 0.35 },
                    new GradientStop { Color = Color.FromArgb(255, 95, 211, 154), Offset = 0.65 },
                    new GradientStop { Color = Color.FromArgb(255, 111, 168, 255), Offset = 1 },
                },
            },
        });
        content.Children.Add(Theme.Icon("\uE710", 9, new SolidColorBrush(Color.FromArgb(255, 20, 20, 24))));
        var button = new Button
        {
            Style = Theme.Style("SubtleButtonStyle"),
            Padding = new Thickness(3),
            CornerRadius = new CornerRadius((swatchSize + 6) / 2),
            Content = content,
            Flyout = flyout,
        };
        ToolTipService.SetToolTip(button, "Personalizar cor…");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "Personalizar cor");
        return button;
    }

    private void OnFlyoutOpening(object? sender, object e)
    {
        if (_picker is null) return;
        _suppress = true;
        _picker.Color = AppearanceService.Parse(_current(), Color.FromArgb(255, 128, 128, 128));
        _suppress = false;
    }

    private void OnPickerColorChanged(ColorPicker sender, ColorChangedEventArgs e)
    {
        if (_suppress || !_live) return;
        _pick(AppearanceService.ToHex(e.NewColor));
        Refresh();
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_picker is null) return;
        _pick(AppearanceService.ToHex(_picker.Color));
        Refresh();
        _flyout?.Hide();
    }

    /// <summary>Updates the selection ring to the current colour.</summary>
    public void Refresh()
    {
        var cur = Core.Accounts.HexColor.Normalize(_current());
        foreach (var (hex, ring) in _swatches)
        {
            ring.BorderBrush = string.Equals(Core.Accounts.HexColor.Normalize(hex), cur, StringComparison.OrdinalIgnoreCase)
                ? Theme.TextPrimary
                : Theme.Transparent;
        }
    }
}
