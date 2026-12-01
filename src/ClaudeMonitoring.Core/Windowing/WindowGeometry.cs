namespace ClaudeMonitoring.Core.Windowing;

/// <summary>Rectangle in physical (virtual-screen) pixels.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public static PixelRect FromEdges(int left, int top, int right, int bottom) => new(left, top, right - left, bottom - top);

    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    /// <summary>True when this rectangle fully covers <paramref name="other"/>.</summary>
    public bool Covers(PixelRect other) => X <= other.X && Y <= other.Y && Right >= other.Right && Bottom >= other.Bottom;

    public long IntersectionArea(PixelRect other)
    {
        var w = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        var h = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return w > 0 && h > 0 ? (long)w * h : 0;
    }
}

/// <summary>One display as seen by the window placement logic.</summary>
/// <param name="Device">GDI device name (e.g. <c>\\.\DISPLAY1</c>).</param>
/// <param name="Scale">DPI scale (1.0 = 96 dpi).</param>
public sealed record MonitorInfo(string Device, PixelRect Bounds, PixelRect WorkArea, bool IsPrimary, double Scale);

/// <summary>Where the floating window sits, relative to the work area of the monitor it was on.</summary>
public sealed class WindowPlacement
{
    /// <summary>GDI device name of the monitor.</summary>
    public string Monitor { get; set; } = "";

    /// <summary>Window left/top relative to the monitor work area origin (physical pixels).</summary>
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }

    /// <summary>Work area size when saved (lets the position follow resolution changes).</summary>
    public int WorkWidth { get; set; }
    public int WorkHeight { get; set; }

    /// <summary>Window size when saved (physical pixels).</summary>
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }

    /// <summary>Monitor DPI scale when saved.</summary>
    public double Scale { get; set; } = 1.0;

    public bool IsValid => !string.IsNullOrWhiteSpace(Monitor) && WorkWidth > 0 && WorkHeight > 0
        && double.IsFinite(Scale) && Scale > 0;
}

/// <summary>Pure geometry for the floating window: fullscreen detection and multi-monitor placement.</summary>
public static class WindowGeometry
{
    /// <summary>Window classes of the desktop/shell that may cover a monitor without being "an app in fullscreen".</summary>
    public static readonly IReadOnlyList<string> ShellClasses = ["Progman", "WorkerW"];

    public static bool IsShellClass(string? className) =>
        className is not null && ShellClasses.Any(c => string.Equals(c, className, StringComparison.Ordinal));

    /// <summary>Taskbar/tray windows: focusing them (e.g. to click our tray icon) says nothing about fullscreen apps.</summary>
    public static readonly IReadOnlyList<string> NeutralForegroundClasses =
        ["Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland"];

    public static bool IsNeutralForegroundClass(string? className) =>
        className is not null && NeutralForegroundClasses.Any(c => string.Equals(c, className, StringComparison.Ordinal));

    /// <summary>
    /// True when the foreground window counts as a fullscreen app on its monitor: its rect covers the whole
    /// monitor and it is not a regular maximized window (a maximized captioned window with an auto-hide
    /// taskbar can also overhang the monitor by its resize borders).
    /// </summary>
    public static bool IsFullscreen(PixelRect window, PixelRect monitor, string? className, bool maximizedWithCaption)
    {
        if (monitor.Width <= 0 || monitor.Height <= 0 || window.Width <= 0 || window.Height <= 0) return false;
        if (IsShellClass(className)) return false;
        if (maximizedWithCaption) return false;
        return window.Covers(monitor);
    }

    /// <summary>Default spot: top-right corner of the primary work area, <paramref name="margin"/> DIPs inset.</summary>
    public static (int X, int Y) DefaultCorner(MonitorInfo primary, int width, int height, int margin)
    {
        var m = (int)Math.Round(margin * primary.Scale);
        var work = primary.WorkArea;
        return Clamp(work.Right - width - m, work.Y + m, width, height, work);
    }

    public static MonitorInfo? Primary(IReadOnlyList<MonitorInfo> monitors) =>
        monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();

    /// <summary>Clamps a window to stay fully inside <paramref name="work"/> (top-left wins when it does not fit).</summary>
    public static (int X, int Y) Clamp(int x, int y, int width, int height, PixelRect work) =>
        (Math.Clamp(x, work.X, Math.Max(work.X, work.Right - width)),
         Math.Clamp(y, work.Y, Math.Max(work.Y, work.Bottom - height)));

    /// <summary>Monitor showing most of the window rect, or null when it is on none of them.</summary>
    public static MonitorInfo? MonitorFor(PixelRect window, IReadOnlyList<MonitorInfo> monitors)
    {
        MonitorInfo? best = null;
        long bestArea = 0;
        foreach (var m in monitors)
        {
            var area = window.IntersectionArea(m.Bounds);
            if (area > bestArea)
            {
                bestArea = area;
                best = m;
            }
        }
        return best;
    }

    /// <summary>Records the window position relative to <paramref name="monitor"/>'s work area.</summary>
    public static WindowPlacement Capture(PixelRect window, MonitorInfo monitor) => new()
    {
        Monitor = monitor.Device,
        OffsetX = window.X - monitor.WorkArea.X,
        OffsetY = window.Y - monitor.WorkArea.Y,
        WorkWidth = monitor.WorkArea.Width,
        WorkHeight = monitor.WorkArea.Height,
        WindowWidth = window.Width,
        WindowHeight = window.Height,
        Scale = monitor.Scale,
    };

    /// <summary>
    /// Maps a saved placement onto <paramref name="monitor"/>: each axis keeps its distance to the nearest
    /// work-area edge (so a window in the top-right corner stays there after a resolution change), distances are
    /// rescaled when the DPI changed, and the result is clamped inside the work area. Anchoring uses the saved
    /// window size (rescaled), not the current one: at startup the window does not have its content size yet,
    /// and zoom changes grow the window from its top-left corner without re-saving.
    /// </summary>
    public static (int X, int Y) MapToMonitor(WindowPlacement saved, MonitorInfo monitor, int width, int height)
    {
        var ratio = saved.Scale > 0 && monitor.Scale > 0 ? monitor.Scale / saved.Scale : 1.0;
        var work = monitor.WorkArea;
        var anchorW = saved.WindowWidth > 0 ? (int)Math.Round(saved.WindowWidth * ratio) : width;
        var anchorH = saved.WindowHeight > 0 ? (int)Math.Round(saved.WindowHeight * ratio) : height;
        var x = work.X + MapAxis(saved.OffsetX, saved.WindowWidth, saved.WorkWidth, anchorW, work.Width, ratio);
        var y = work.Y + MapAxis(saved.OffsetY, saved.WindowHeight, saved.WorkHeight, anchorH, work.Height, ratio);
        return Clamp(x, y, width, height, work);
    }

    private static int MapAxis(int offset, int oldSize, int oldWork, int newSize, int newWork, double ratio)
    {
        var center = offset + oldSize / 2.0;
        if (center <= oldWork / 2.0) return (int)Math.Round(offset * ratio);
        var fromEnd = oldWork - (offset + oldSize); // distance between the window's far edge and the work-area end
        return newWork - newSize - (int)Math.Round(fromEnd * ratio);
    }

    /// <summary>
    /// Where to put the floating window: back on the saved monitor at the same relative spot; on the primary
    /// monitor's default corner when that monitor is gone; legacy absolute coordinates (settings from before the
    /// per-monitor placement) are clamped to the monitor they are on, or also fall back to the default corner.
    /// </summary>
    public static (int X, int Y) Resolve(WindowPlacement? saved, double? legacyX, double? legacyY,
        int width, int height, IReadOnlyList<MonitorInfo> monitors, int margin)
    {
        var primary = Primary(monitors);
        if (primary is null) return ((int)(legacyX ?? 0), (int)(legacyY ?? 0));
        if (saved is { IsValid: true })
        {
            var monitor = monitors.FirstOrDefault(m => string.Equals(m.Device, saved.Monitor, StringComparison.OrdinalIgnoreCase));
            return monitor is null ? DefaultCorner(primary, width, height, margin) : MapToMonitor(saved, monitor, width, height);
        }
        if (legacyX is { } lx && legacyY is { } ly && double.IsFinite(lx) && double.IsFinite(ly))
        {
            var rect = new PixelRect((int)lx, (int)ly, width, height);
            if (MonitorFor(rect, monitors) is { } on) return Clamp(rect.X, rect.Y, width, height, on.WorkArea);
        }
        return DefaultCorner(primary, width, height, margin);
    }
}

/// <summary>What the floating window should do after an auto-hide evaluation.</summary>
public enum AutoHideAction
{
    None,
    Hide,
    Show,
}

/// <summary>
/// Decides when the floating window is temporarily hidden because a fullscreen app covers its monitor.
/// The temporary hide never touches the user's own visibility choice; when the user explicitly shows the
/// window during a fullscreen session it is left alone until another window takes the foreground.
/// Callers skip evaluations while a "neutral" window (ours, the taskbar/tray) is in the foreground.
/// </summary>
public sealed class FullscreenAutoHide
{
    private long? _suppressedFor;
    private long? _lastFullscreen;

    /// <summary>True while the window is hidden by this logic (not by the user).</summary>
    public bool AutoHidden { get; private set; }

    /// <summary>Fullscreen window the user chose to see the floating window over (null = none).</summary>
    public long? SuppressedFor => _suppressedFor;

    /// <param name="enabled">The "hide in fullscreen" setting.</param>
    /// <param name="userWantsVisible">The user's persisted choice (shown/hidden).</param>
    /// <param name="isVisible">Whether the window is currently on screen.</param>
    /// <param name="fullscreenWindow">Handle of a fullscreen foreground window on the floating window's monitor, or null.</param>
    public AutoHideAction Evaluate(bool enabled, bool userWantsVisible, bool isVisible, long? fullscreenWindow)
    {
        _lastFullscreen = fullscreenWindow;
        if (_suppressedFor is { } s && s != fullscreenWindow) _suppressedFor = null;
        if (AutoHidden)
        {
            if (enabled && userWantsVisible && fullscreenWindow is not null) return AutoHideAction.None;
            AutoHidden = false;
            return userWantsVisible && !isVisible ? AutoHideAction.Show : AutoHideAction.None;
        }
        if (enabled && userWantsVisible && isVisible && fullscreenWindow is { } fs && fs != _suppressedFor)
        {
            AutoHidden = true;
            return AutoHideAction.Hide;
        }
        return AutoHideAction.None;
    }

    /// <summary>
    /// The user showed the window: do not auto-hide it again for the current fullscreen window. When a neutral
    /// window has the focus (the tray icon that was just clicked), the fullscreen window of the last evaluation is used.
    /// </summary>
    public void UserShown(long? currentFullscreen, bool foregroundIsNeutral)
    {
        AutoHidden = false;
        _suppressedFor = foregroundIsNeutral ? _lastFullscreen : currentFullscreen;
    }

    /// <summary>The user hid the window: it stays hidden after the fullscreen app ends.</summary>
    public void UserHidden() => AutoHidden = false;
}
