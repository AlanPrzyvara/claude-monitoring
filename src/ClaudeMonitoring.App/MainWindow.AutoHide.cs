using ClaudeMonitoring.App.Interop;
using ClaudeMonitoring.Core.Windowing;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace ClaudeMonitoring.App;

/// <summary>
/// Temporarily hides the floating window while another app is fullscreen on its monitor (games, videos,
/// presentations). Event-driven (foreground changes + the foreground window's moves/resizes) with a light
/// poll as a fallback. Never changes <see cref="Core.Accounts.AppSettings.WindowVisible"/>.
/// </summary>
public sealed partial class MainWindow
{
    // fallback only: the WinEvent hooks (foreground + its moves/resizes) catch the changes right away
    private static readonly TimeSpan FullscreenPollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FullscreenEventDelay = TimeSpan.FromMilliseconds(150);

    private readonly FullscreenAutoHide _autoHide = new();
    private DispatcherQueueTimer? _fullscreenPoll;
    private DispatcherQueueTimer? _fullscreenDelay;
    private DisplayInterop.WinEventProc? _winEventProc; // must stay referenced while the hooks exist
    private IntPtr _foregroundHook;
    private IntPtr _locationHook;
    private uint _locationHookPid;

    /// <summary>Starts/stops watching according to <see cref="Core.Accounts.AppSettings.HideInFullscreen"/> (live).</summary>
    public void ApplyFullscreenSetting()
    {
        if (_settings.HideInFullscreen) StartFullscreenWatch();
        else StopFullscreenWatch();
        EvaluateFullscreen();
    }

    private void StartFullscreenWatch()
    {
        if (_fullscreenPoll is null)
        {
            _fullscreenPoll = DispatcherQueue.CreateTimer();
            _fullscreenPoll.Interval = FullscreenPollInterval;
            _fullscreenPoll.Tick += (_, _) => EvaluateFullscreen();
            _fullscreenDelay = DispatcherQueue.CreateTimer();
            _fullscreenDelay.Interval = FullscreenEventDelay;
            _fullscreenDelay.IsRepeating = false;
            _fullscreenDelay.Tick += (_, _) => EvaluateFullscreen();
        }
        // hidden by the user: nothing to hide or bring back until it is shown (OnShownChanged restarts it)
        if (_settings.WindowVisible) _fullscreenPoll.Start();
        if (_foregroundHook != IntPtr.Zero) return;
        try
        {
            _winEventProc ??= OnWinEvent;
            _foregroundHook = DisplayInterop.SetWinEventHook(DisplayInterop.EVENT_SYSTEM_FOREGROUND, DisplayInterop.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _winEventProc, 0, 0, DisplayInterop.WINEVENT_OUTOFCONTEXT);
            HookForegroundLocation(DisplayInterop.Foreground());
        }
        catch
        {
            // the poll still covers it
        }
    }

    private void StopFullscreenWatch()
    {
        _fullscreenPoll?.Stop();
        _fullscreenDelay?.Stop();
        UnhookLocation();
        if (_foregroundHook != IntPtr.Zero)
        {
            try
            {
                DisplayInterop.UnhookWinEvent(_foregroundHook);
            }
            catch
            {
                // ignore
            }
            _foregroundHook = IntPtr.Zero;
        }
    }

    /// <summary>Location changes are only watched for the foreground window's process (a global hook would see every cursor move).</summary>
    private void HookForegroundLocation(IntPtr foreground)
    {
        var pid = foreground == IntPtr.Zero ? 0 : DisplayInterop.ProcessIdOf(foreground);
        if (pid == (uint)Environment.ProcessId) pid = 0;
        if (pid == _locationHookPid && (pid == 0 || _locationHook != IntPtr.Zero)) return;
        UnhookLocation();
        if (pid == 0 || _winEventProc is null) return;
        _locationHook = DisplayInterop.SetWinEventHook(DisplayInterop.EVENT_OBJECT_LOCATIONCHANGE, DisplayInterop.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero, _winEventProc, pid, 0, DisplayInterop.WINEVENT_OUTOFCONTEXT);
        _locationHookPid = pid;
    }

    private void UnhookLocation()
    {
        if (_locationHook != IntPtr.Zero)
        {
            try
            {
                DisplayInterop.UnhookWinEvent(_locationHook);
            }
            catch
            {
                // ignore
            }
        }
        _locationHook = IntPtr.Zero;
        _locationHookPid = 0;
    }

    private void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (evt == DisplayInterop.EVENT_SYSTEM_FOREGROUND)
            {
                HookForegroundLocation(hwnd);
            }
            else if (idObject != DisplayInterop.OBJID_WINDOW || idChild != 0 || hwnd != DisplayInterop.Foreground())
            {
                return; // carets, cursors, child windows, background windows
            }
            // coalesce bursts (window drags, mode switches) into one check
            if (_fullscreenDelay is { IsRunning: false } delay) delay.Start();
        }
        catch
        {
            // a hook callback must never throw
        }
    }

    private void EvaluateFullscreen()
    {
        if (_exiting || _pressed) return;
        var enabled = _settings.HideInFullscreen;
        long? fullscreen = null;
        if (enabled && !DisplayInterop.TryGetFullscreenForeground(_hwnd, out fullscreen)) return; // ours/taskbar focused
        switch (_autoHide.Evaluate(enabled, _settings.WindowVisible, AppWindow.IsVisible, fullscreen))
        {
            case AutoHideAction.Hide:
                AppWindow.Hide();
                ShownChanged?.Invoke(false);
                break;
            case AutoHideAction.Show:
                AppWindow.Show(false);
                NativeMethods.SetTopmost(_hwnd, _settings.Pinned);
                ShownChanged?.Invoke(true);
                break;
        }
    }

    /// <summary>Called by <see cref="ShowWindow"/>: an explicit show wins over the current fullscreen app.</summary>
    private void OnUserShown()
    {
        long? fullscreen = null;
        var neutral = _settings.HideInFullscreen && !DisplayInterop.TryGetFullscreenForeground(_hwnd, out fullscreen);
        _autoHide.UserShown(fullscreen, neutral);
    }
}
