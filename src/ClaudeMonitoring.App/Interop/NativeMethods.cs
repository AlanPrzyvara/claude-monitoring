using System.Runtime.InteropServices;

namespace ClaudeMonitoring.App.Interop;

internal static class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    public static extern int GetSystemMetricsForDpi(int index, uint dpi);

    public const int SM_CXSMICON = 49;

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWA_BORDER_COLOR = 34;
    public const int DWMWCP_ROUND = 2;
    public const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    public static void SetRoundedCorners(IntPtr hwnd)
    {
        try
        {
            var pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch
        {
            // pre-Windows 11: square corners
        }
    }

    /// <summary>Dark non-client frame (border, and caption when the system draws it).</summary>
    public static void UseDarkFrame(IntPtr hwnd)
    {
        try
        {
            var on = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        }
        catch
        {
            // older Windows
        }
    }

    /// <summary>Sets the DWM 1px window border colour (Windows 11). <paramref name="rgb"/> is 0xRRGGBB or <see cref="DWMWA_COLOR_NONE"/>.</summary>
    public static void SetBorderColor(IntPtr hwnd, uint rgb)
    {
        try
        {
            // COLORREF is 0x00BBGGRR
            var colorref = rgb == DWMWA_COLOR_NONE ? unchecked((int)DWMWA_COLOR_NONE)
                : (int)(((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF));
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref colorref, sizeof(int));
        }
        catch
        {
            // not supported before Windows 11
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOOWNERZORDER = 0x0200;

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_NCCALCSIZE = 0x0083;
    private static SubclassProc? _frameless; // kept alive for the process lifetime

    /// <summary>
    /// Makes the whole window client area. A border-less OverlappedPresenter keeps a classic dialog frame
    /// (WS_DLGFRAME, which it re-applies if removed) that shows as a light 2–3 px edge and eats client space;
    /// answering WM_NCCALCSIZE removes it while DWM keeps the rounded corners and its own 1 px border.
    /// </summary>
    public static void RemoveNonClientFrame(IntPtr hwnd)
    {
        try
        {
            _frameless ??= (h, msg, w, l, _, _) => msg == WM_NCCALCSIZE && w != IntPtr.Zero ? IntPtr.Zero : DefSubclassProc(h, msg, w, l);
            SetWindowSubclass(hwnd, _frameless, (UIntPtr)0xC1A0DE, UIntPtr.Zero);
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_FRAMECHANGED);
        }
        catch
        {
            // cosmetic only
        }
    }

    /// <summary>Applies/removes WS_EX_TOPMOST directly (keeps the presenter's flag honest after frame changes).</summary>
    public static void SetTopmost(IntPtr hwnd, bool topmost)
    {
        try
        {
            SetWindowPos(hwnd, topmost ? new IntPtr(-1) : new IntPtr(-2), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
        catch
        {
            // ignore
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_BLURBEHIND
    {
        public uint dwFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fEnable;
        public IntPtr hRgnBlur;
        [MarshalAs(UnmanagedType.Bool)] public bool fTransitionOnMaximized;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmEnableBlurBehindWindow(IntPtr hwnd, ref DWM_BLURBEHIND blurBehind);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr obj);

    /// <summary>
    /// Makes DWM honour the alpha channel of the window surface (blur-behind with an empty region = no blur),
    /// which is what lets a translucent backdrop brush show the desktop behind the window.
    /// </summary>
    public static void SetPerPixelAlpha(IntPtr hwnd, bool enable)
    {
        try
        {
            var region = enable ? CreateRectRgn(-2, -2, -1, -1) : IntPtr.Zero;
            var bb = new DWM_BLURBEHIND { dwFlags = enable ? 0x1u | 0x2u : 0x1u, fEnable = enable, hRgnBlur = region };
            DwmEnableBlurBehindWindow(hwnd, ref bb);
            if (region != IntPtr.Zero) DeleteObject(region);
        }
        catch
        {
            // not available: the window just stays opaque
        }
    }

    /// <summary>Small-icon size (tray icon) in physical pixels at the system DPI.</summary>
    public static int SmallIconSize()
    {
        try
        {
            var size = GetSystemMetricsForDpi(SM_CXSMICON, GetDpiForSystem());
            return size > 0 ? size : 16;
        }
        catch
        {
            return 16;
        }
    }
}
