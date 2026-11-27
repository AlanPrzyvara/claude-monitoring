using System.Runtime.InteropServices;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Accounts;

namespace ClaudeMonitoring.App.Interop;

/// <summary>
/// Global shortcuts via RegisterHotKey on the (always existing, possibly hidden) floating window. WM_HOTKEY is
/// picked up by a window subclass. Registration failures (combination taken by Windows or another app) are
/// reported per shortcut instead of throwing.
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    private const uint WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    private readonly IntPtr _hwnd;
    private readonly SubclassProc _proc;
    private readonly Dictionary<int, string> _ids = [];
    private readonly Dictionary<string, bool> _status = [];
    private int _nextId = 0x4D00;

    public HotkeyManager(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _proc = WndProc;
        SetWindowSubclass(hwnd, _proc, (UIntPtr)0xC1A0DF, UIntPtr.Zero);
    }

    /// <summary>Raised on the UI thread with the shortcut id.</summary>
    public event Action<string>? Pressed;

    /// <summary>True = registered, false = failed; missing = not registered (disabled / not set).</summary>
    public IReadOnlyDictionary<string, bool> Status => _status;

    /// <summary>(Re)registers all enabled shortcuts. Returns the ids that failed.</summary>
    public List<string> Apply(IEnumerable<ShortcutBinding> shortcuts)
    {
        UnregisterAll();
        var failed = new List<string>();
        foreach (var s in shortcuts)
        {
            if (!s.Enabled || !s.IsSet) continue;
            var id = _nextId++;
            if (RegisterHotKey(_hwnd, id, (uint)s.Modifiers | MOD_NOREPEAT, (uint)s.Key))
            {
                _ids[id] = s.Id;
                _status[s.Id] = true;
                Log.Info($"hotkey {s.Id} registered ({Shortcuts.Format(s.Modifiers, s.Key)})");
            }
            else
            {
                _status[s.Id] = false;
                failed.Add(s.Id);
                Log.Info($"hotkey {s.Id} failed ({Shortcuts.Format(s.Modifiers, s.Key)}), error {Marshal.GetLastPInvokeError()}");
            }
        }
        return failed;
    }

    public void UnregisterAll()
    {
        foreach (var id in _ids.Keys) UnregisterHotKey(_hwnd, id);
        _ids.Clear();
        _status.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData)
    {
        if (msg == WM_HOTKEY && _ids.TryGetValue((int)wParam, out var name))
        {
            Pressed?.Invoke(name);
            return IntPtr.Zero;
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        UnregisterAll();
        RemoveWindowSubclass(_hwnd, _proc, (UIntPtr)0xC1A0DF);
    }
}
