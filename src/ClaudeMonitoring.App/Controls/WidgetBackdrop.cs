using System.Runtime.InteropServices;
using ClaudeMonitoring.Core.Accounts;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ClaudeMonitoring.App.Controls;

/// <summary>
/// Backdrop of the floating window, configurable live:
/// <list type="bullet">
/// <item><b>acrylic</b>: blurred desktop (DesktopAcrylicController) kept "active" even when the widget is not focused;</item>
/// <item><b>mica</b>: wallpaper-tinted Mica (MicaController), also kept active;</item>
/// <item><b>transparent</b>: a plain colour brush with alpha (see-through, no blur), like WinUIEx's TransparentTintBackdrop.</item>
/// </list>
/// The stock backdrops fall back to a flat opaque colour whenever the window is inactive — for a widget that is
/// almost never focused that made the window look solid black; here the configuration always reports "active".
/// </summary>
public sealed partial class WidgetBackdrop : SystemBackdrop
{
    private readonly string _mode;
    private Color _tint;
    private double _opacity;
    private DesktopAcrylicController? _acrylic;
    private MicaController? _mica;
    private SystemBackdropConfiguration? _config;
    private ICompositionSupportsSystemBackdrop? _target;
    private static Windows.UI.Composition.Compositor? _systemCompositor;

    public WidgetBackdrop(string mode, Color tint, double opacity)
    {
        _mode = mode;
        _tint = tint;
        _opacity = opacity;
    }

    public string Mode => _mode;

    /// <summary>Whether <paramref name="mode"/> can be rendered here (otherwise the caller uses a solid background).</summary>
    public static bool IsSupported(string mode) => mode switch
    {
        AppearanceSettings.Acrylic => DesktopAcrylicController.IsSupported(),
        AppearanceSettings.Mica => MicaController.IsSupported(),
        AppearanceSettings.Transparent => true,
        _ => false,
    };

    /// <summary>Applies new tint/opacity without recreating the backdrop.</summary>
    public void Update(Color tint, double opacity)
    {
        _tint = tint;
        _opacity = Math.Clamp(opacity, 0, 1);
        if (_acrylic is not null)
        {
            _acrylic.TintColor = _tint;
            _acrylic.TintOpacity = (float)_opacity;
            _acrylic.LuminosityOpacity = AcrylicLuminosity(_opacity);
            _acrylic.FallbackColor = Opaque(_tint);
        }
        if (_mica is not null)
        {
            _mica.TintColor = _tint;
            _mica.TintOpacity = (float)_opacity;
            _mica.LuminosityOpacity = (float)_opacity;
            _mica.FallbackColor = Opaque(_tint);
        }
        if (_mode == AppearanceSettings.Transparent && _target is not null) _target.SystemBackdrop = TransparentBrush();
    }

    // low opacity = mostly blur; high opacity = mostly tint
    private static float AcrylicLuminosity(double o) => (float)(0.08 + 0.87 * o);

    private static Color Opaque(Color c) => Color.FromArgb(255, c.R, c.G, c.B);

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        _target = connectedTarget;
        _config = new SystemBackdropConfiguration { IsInputActive = true, Theme = SystemBackdropTheme.Dark };
        switch (_mode)
        {
            case AppearanceSettings.Acrylic:
                _acrylic = new DesktopAcrylicController { Kind = DesktopAcrylicKind.Base };
                Update(_tint, _opacity);
                _acrylic.AddSystemBackdropTarget(connectedTarget);
                _acrylic.SetSystemBackdropConfiguration(_config);
                break;
            case AppearanceSettings.Mica:
                _mica = new MicaController { Kind = MicaKind.BaseAlt };
                Update(_tint, _opacity);
                _mica.AddSystemBackdropTarget(connectedTarget);
                _mica.SetSystemBackdropConfiguration(_config);
                break;
            default:
                connectedTarget.SystemBackdrop = TransparentBrush();
                break;
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        if (_acrylic is not null)
        {
            _acrylic.RemoveSystemBackdropTarget(disconnectedTarget);
            _acrylic.Dispose();
            _acrylic = null;
        }
        if (_mica is not null)
        {
            _mica.RemoveSystemBackdropTarget(disconnectedTarget);
            _mica.Dispose();
            _mica = null;
        }
        if (_mode == AppearanceSettings.Transparent) disconnectedTarget.SystemBackdrop = null;
        _target = null;
    }

    private Windows.UI.Composition.CompositionBrush TransparentBrush()
    {
        EnsureSystemDispatcherQueue();
        _systemCompositor ??= new Windows.UI.Composition.Compositor();
        return _systemCompositor.CreateColorBrush(Color.FromArgb((byte)Math.Round(_opacity * 255), _tint.R, _tint.G, _tint.B));
    }

    // Windows.UI.Composition needs a Windows.System.DispatcherQueue on the UI thread (WinUI only creates the
    // Microsoft.UI one).
    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        public int Size;
        public int ThreadType;
        public int ApartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

    private static IntPtr _queueController;

    private static void EnsureSystemDispatcherQueue()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() is not null || _queueController != IntPtr.Zero) return;
        var options = new DispatcherQueueOptions { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2, ApartmentType = 0 };
        CreateDispatcherQueueController(options, out _queueController);
    }
}
