using System.Runtime.InteropServices;
using System.Text;
using ClaudeMonitoring.Core.Windowing;

namespace ClaudeMonitoring.App.Interop;

/// <summary>Monitors, foreground-window geometry and display-change notifications (Win32).</summary>
internal static class DisplayInterop
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly PixelRect ToPixelRect() => PixelRect.FromEdges(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    private const uint MONITOR_DEFAULTTONULL = 0;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint MONITORINFOF_PRIMARY = 1;
    private const int GWL_STYLE = -16;
    private const long WS_CAPTION = 0x00C00000;

    /// <summary>All attached monitors (empty if enumeration fails).</summary>
    public static List<MonitorInfo> GetMonitors()
    {
        var list = new List<MonitorInfo>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
            {
                if (Describe(h) is { } m) list.Add(m);
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            list.Clear();
        }
        return list;
    }

    private static MonitorInfo? Describe(IntPtr monitor)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>(), szDevice = "" };
        if (!GetMonitorInfo(monitor, ref info)) return null;
        var scale = 1.0;
        try
        {
            if (GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0) scale = dpi / 96.0;
        }
        catch
        {
            // pre-8.1: assume 100%
        }
        return new MonitorInfo(info.szDevice ?? "", info.rcMonitor.ToPixelRect(), info.rcWork.ToPixelRect(),
            (info.dwFlags & MONITORINFOF_PRIMARY) != 0, scale);
    }

    /// <summary>Monitor nearest to the window (also works while it is hidden).</summary>
    public static MonitorInfo? MonitorOf(IntPtr hwnd)
    {
        try
        {
            var h = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            return h == IntPtr.Zero ? null : Describe(h);
        }
        catch
        {
            return null;
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    /// <summary>
    /// Reads the foreground window. Returns false when it is "neutral" — one of our own windows or the
    /// taskbar/tray — and says nothing about fullscreen apps (keep the current state). Otherwise
    /// <paramref name="fullscreen"/> is its handle when it is a fullscreen app on the same monitor as
    /// <paramref name="ours"/>, or null.
    /// </summary>
    public static bool TryGetFullscreenForeground(IntPtr ours, out long? fullscreen)
    {
        fullscreen = null;
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return true;
            GetWindowThreadProcessId(fg, out var pid);
            if (fg == ours || pid == (uint)Environment.ProcessId) return false;
            var cls = ClassOf(fg);
            if (WindowGeometry.IsNeutralForegroundClass(cls)) return false;
            if (!IsWindowVisible(fg) || IsIconic(fg)) return true;

            var monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONULL);
            if (monitor == IntPtr.Zero || monitor != MonitorFromWindow(ours, MONITOR_DEFAULTTONEAREST)) return true;
            if (!GetWindowRect(fg, out var rect)) return true;
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>(), szDevice = "" };
            if (!GetMonitorInfo(monitor, ref info)) return true;

            var style = GetWindowLongPtr(fg, GWL_STYLE).ToInt64();
            var maximizedWithCaption = IsZoomed(fg) && (style & WS_CAPTION) == WS_CAPTION;
            if (WindowGeometry.IsFullscreen(rect.ToPixelRect(), info.rcMonitor.ToPixelRect(), cls, maximizedWithCaption))
                fullscreen = fg.ToInt64();
        }
        catch
        {
            // treat as "no fullscreen app"
        }
        return true;
    }

    private static string ClassOf(IntPtr hwnd)
    {
        var cls = new StringBuilder(256);
        return GetClassName(hwnd, cls, cls.Capacity) > 0 ? cls.ToString() : "";
    }

    // ---------- WinEvent hooks (foreground + its location) ----------

    public delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnhookWinEvent(IntPtr hook);

    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    public const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    public const int OBJID_WINDOW = 0;

    public static uint ProcessIdOf(IntPtr hwnd)
    {
        try
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            return pid;
        }
        catch
        {
            return 0;
        }
    }

    public static IntPtr Foreground()
    {
        try
        {
            return GetForegroundWindow();
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    // ---------- display changes ----------

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_DISPLAYCHANGE = 0x007E;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const int SPI_SETWORKAREA = 0x002F;
    private static readonly List<SubclassProc> DisplayProcs = []; // kept alive for the process lifetime

    /// <summary>Calls <paramref name="changed"/> (on the window thread) when monitors or work areas change.</summary>
    public static void WatchDisplayChanges(IntPtr hwnd, Action changed)
    {
        try
        {
            SubclassProc proc = (h, msg, w, l, _, _) =>
            {
                if (msg == WM_DISPLAYCHANGE || (msg == WM_SETTINGCHANGE && w.ToInt64() == SPI_SETWORKAREA))
                {
                    try
                    {
                        changed();
                    }
                    catch
                    {
                        // never break the window procedure
                    }
                }
                return DefSubclassProc(h, msg, w, l);
            };
            DisplayProcs.Add(proc);
            SetWindowSubclass(hwnd, proc, (UIntPtr)0xC1A0DF, UIntPtr.Zero);
        }
        catch
        {
            // no live re-placement; startup placement still works
        }
    }
}
