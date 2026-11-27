using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ClaudeMonitoring.App.Controls;

/// <summary>
/// Dark desktop acrylic that stays "active" even when the window is not focused (a floating widget is
/// rarely focused, and the stock backdrop would fall back to a flat colour). Falls back to the controller's
/// solid <see cref="FallbackColor"/> when transparency effects are off / unsupported.
/// </summary>
public sealed partial class WidgetBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _config;

    public static bool IsSupported => DesktopAcrylicController.IsSupported();

    public Color TintColor { get; init; } = Color.FromArgb(255, 21, 21, 26);
    public float TintOpacity { get; init; } = 0.74f;
    public float LuminosityOpacity { get; init; } = 0.9f;
    public Color FallbackColor { get; init; } = Color.FromArgb(255, 27, 27, 32);

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        if (_controller is not null) return;
        _config = new SystemBackdropConfiguration { IsInputActive = true, Theme = SystemBackdropTheme.Dark };
        _controller = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Base,
            TintColor = TintColor,
            TintOpacity = TintOpacity,
            LuminosityOpacity = LuminosityOpacity,
            FallbackColor = FallbackColor,
        };
        _controller.AddSystemBackdropTarget(connectedTarget);
        _controller.SetSystemBackdropConfiguration(_config);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        if (_controller is null) return;
        _controller.RemoveSystemBackdropTarget(disconnectedTarget);
        _controller.Dispose();
        _controller = null;
    }
}
