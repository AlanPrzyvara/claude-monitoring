using ClaudeMonitoring.App.Interop;
using ClaudeMonitoring.Core.Windowing;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace ClaudeMonitoring.App;

/// <summary>
/// Multi-monitor position of the floating window: remembers the monitor and the spot relative to its work area,
/// and puts the window back there at startup and whenever displays change (or on the primary monitor's default
/// corner when that monitor is gone).
/// </summary>
public sealed partial class MainWindow
{
    private static readonly TimeSpan DisplayChangeDelay = TimeSpan.FromMilliseconds(700);

    private DispatcherQueueTimer? _replaceTimer;
    private double _lastRasterScale;

    private void StartDisplayWatch() => DisplayInterop.WatchDisplayChanges(_hwnd, ScheduleReplace);

    /// <summary>XamlRoot changes: only a DPI change (scale setting, monitor swap) is a display change.</summary>
    private void OnRasterScaleChanged(double scale)
    {
        var previous = _lastRasterScale;
        _lastRasterScale = scale;
        if (previous > 0 && Math.Abs(previous - scale) > 0.001) ScheduleReplace();
    }

    /// <summary>Displays come and go in bursts and the work areas settle late: re-place once things are quiet.</summary>
    private void ScheduleReplace()
    {
        if (_replaceTimer is null)
        {
            _replaceTimer = DispatcherQueue.CreateTimer();
            _replaceTimer.Interval = DisplayChangeDelay;
            _replaceTimer.IsRepeating = false;
            _replaceTimer.Tick += (_, _) =>
            {
                if (_exiting || !_positioned) return;
                if (_pressed || _dragging)
                {
                    ScheduleReplace(); // after the drag (which saves its own placement)
                    return;
                }
                MoveToSavedPlacement();
            };
        }
        _replaceTimer.Stop();
        _replaceTimer.Start();
    }

    private void PlaceInitially()
    {
        _positioned = true;
        MoveToSavedPlacement();
        // migration: settings from before the per-monitor placement only have WindowX/WindowY
        if (_settings.WindowPlacement is null && _settings.WindowX is not null && _settings.WindowY is not null)
        {
            SavePlacement(AppWindow.Position);
        }
    }

    /// <summary>Moves to the saved monitor/spot (does not save: if the monitor is only temporarily gone, the spot is kept for its return).</summary>
    private void MoveToSavedPlacement()
    {
        var size = AppWindow.Size;
        var monitors = DisplayInterop.GetMonitors();
        PointInt32 target;
        if (monitors.Count > 0)
        {
            var (x, y) = WindowGeometry.Resolve(_settings.WindowPlacement, _settings.WindowX, _settings.WindowY,
                size.Width, size.Height, monitors, EdgeMargin);
            target = new PointInt32(x, y);
        }
        else if (_settings.WindowX is { } lx && _settings.WindowY is { } ly)
        {
            target = ClampToWorkArea(new PointInt32((int)lx, (int)ly), size);
        }
        else
        {
            var work = DisplayArea.Primary.WorkArea;
            var margin = (int)(EdgeMargin * Scale);
            target = new PointInt32(work.X + work.Width - size.Width - margin, work.Y + margin);
        }
        var pos = AppWindow.Position;
        if (pos.X != target.X || pos.Y != target.Y) AppWindow.Move(target);
    }

    /// <summary>Saves the absolute position (kept for compatibility) and the monitor-relative placement.</summary>
    private void SavePlacement(PointInt32 pos)
    {
        _settings.WindowX = pos.X;
        _settings.WindowY = pos.Y;
        var size = AppWindow.Size;
        var rect = new PixelRect(pos.X, pos.Y, size.Width, size.Height);
        if ((WindowGeometry.MonitorFor(rect, DisplayInterop.GetMonitors()) ?? DisplayInterop.MonitorOf(_hwnd)) is { } monitor)
        {
            _settings.WindowPlacement = WindowGeometry.Capture(rect, monitor);
        }
        _saveSettings();
    }
}
