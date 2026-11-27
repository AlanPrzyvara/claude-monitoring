using System.Runtime.InteropServices;
using ClaudeMonitoring.Core;

namespace ClaudeMonitoring.App.Interop;

/// <summary>
/// Gets the text selected in the foreground app: waits until the shortcut's modifiers are released, saves the
/// clipboard, sends Ctrl+C, waits for the clipboard sequence number to change, reads the text and restores the
/// previous clipboard (all memory-based formats). Falls back to the current clipboard text when nothing was copied.
/// </summary>
internal static class SelectionCapture
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr mem);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr mem);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(IntPtr mem);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr mem);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr mem);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const long MaxSavedBytes = 64L * 1024 * 1024;

    // GDI-handle based formats cannot be copied as memory blocks (bitmap, metafile, palette, enhanced metafile, owner display, DSP*)
    private static readonly HashSet<uint> HandleFormats = [2, 3, 9, 14, 0x80, 0x82, 0x83, 0x8E];

    // 64-bit layout (the app ships x64/ARM64 only): type at 0, union at 8, union sized by MOUSEINPUT (32 bytes)
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public KEYBDINPUT Ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const int VK_CONTROL = 0x11, VK_SHIFT = 0x10, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_C = 0x43;

    public sealed record Result(string Text, bool FromSelection);

    public static async Task<Result> CaptureAsync(IntPtr clipboardOwner)
    {
        // 1) wait until the user releases the shortcut (otherwise Win+C / Ctrl+Alt+C would be sent)
        var waited = 0;
        while (AnyModifierDown() && waited < 1500)
        {
            await Task.Delay(15);
            waited += 15;
        }
        await Task.Delay(30);

        // 2) save the clipboard
        var saved = Save(clipboardOwner);
        var before = GetClipboardSequenceNumber();

        // 3) Ctrl+C in the foreground app
        SendCtrlC();
        var changed = false;
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(15);
            if (GetClipboardSequenceNumber() != before)
            {
                changed = true;
                await Task.Delay(40); // let the app finish writing all formats
                break;
            }
        }

        Log.Info($"quick note: foreground {GetForegroundWindow()}, clipboard changed={changed}");
        if (!changed)
        {
            var current = saved?.FirstOrDefault(f => f.Format == CF_UNICODETEXT) is { } t ? DecodeText(t.Data) : "";
            return new Result(current, false);
        }

        var selected = ReadText(clipboardOwner);
        Restore(clipboardOwner, saved);
        return new Result(selected, true);
    }

    private static bool AnyModifierDown() =>
        new[] { VK_CONTROL, VK_SHIFT, VK_MENU, VK_LWIN, VK_RWIN }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);

    private static void SendCtrlC()
    {
        INPUT Key(int vk, bool up) => new() { Type = INPUT_KEYBOARD, Ki = new KEYBDINPUT { Vk = (ushort)vk, Flags = up ? KEYEVENTF_KEYUP : 0 } };
        var inputs = new[] { Key(VK_CONTROL, false), Key(VK_C, false), Key(VK_C, true), Key(VK_CONTROL, true) };
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length) Log.Info($"quick note: SendInput sent {sent}/{inputs.Length}, error {Marshal.GetLastPInvokeError()}");
    }

    private sealed record Saved(uint Format, byte[] Data);

    private static bool Open(IntPtr owner)
    {
        for (var i = 0; i < 10; i++)
        {
            if (OpenClipboard(owner)) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    private static List<Saved>? Save(IntPtr owner)
    {
        if (!Open(owner)) return null;
        try
        {
            var list = new List<Saved>();
            long total = 0;
            for (var f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f))
            {
                if (HandleFormats.Contains(f)) continue;
                var h = GetClipboardData(f);
                if (h == IntPtr.Zero) continue;
                var size = (long)(ulong)GlobalSize(h);
                if (size <= 0 || total + size > MaxSavedBytes) continue;
                var p = GlobalLock(h);
                if (p == IntPtr.Zero) continue;
                try
                {
                    var bytes = new byte[size];
                    Marshal.Copy(p, bytes, 0, (int)size);
                    list.Add(new Saved(f, bytes));
                    total += size;
                }
                finally
                {
                    GlobalUnlock(h);
                }
            }
            return list;
        }
        catch (Exception ex)
        {
            Log.Error("clipboard save failed", ex);
            return null;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static void Restore(IntPtr owner, List<Saved>? saved)
    {
        if (saved is null || !Open(owner)) return;
        try
        {
            EmptyClipboard();
            foreach (var s in saved)
            {
                var h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)s.Data.Length);
                if (h == IntPtr.Zero) continue;
                var p = GlobalLock(h);
                Marshal.Copy(s.Data, 0, p, s.Data.Length);
                GlobalUnlock(h);
                if (SetClipboardData(s.Format, h) == IntPtr.Zero) GlobalFree(h);
            }
        }
        catch (Exception ex)
        {
            Log.Error("clipboard restore failed", ex);
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static string ReadText(IntPtr owner)
    {
        if (!Open(owner)) return "";
        try
        {
            var h = GetClipboardData(CF_UNICODETEXT);
            if (h == IntPtr.Zero) return "";
            var p = GlobalLock(h);
            try
            {
                return Marshal.PtrToStringUni(p) ?? "";
            }
            finally
            {
                GlobalUnlock(h);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static string DecodeText(byte[] data)
    {
        var s = System.Text.Encoding.Unicode.GetString(data);
        var nul = s.IndexOf('\0');
        return nul >= 0 ? s[..nul] : s;
    }
}
