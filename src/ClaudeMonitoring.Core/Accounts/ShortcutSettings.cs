using System.Text.Json.Serialization;

namespace ClaudeMonitoring.Core.Accounts;

/// <summary>Modifier flags, same values as Win32 RegisterHotKey (MOD_ALT/CONTROL/SHIFT/WIN).</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Ctrl = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>A global shortcut. <see cref="Key"/> is a Win32 virtual-key code (0 = not set).</summary>
public sealed class ShortcutBinding
{
    public const string QuickNote = "quickNote";
    public const string ToggleWindow = "toggleWindow";

    public string Id { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public HotkeyModifiers Modifiers { get; set; }
    public int Key { get; set; }

    [JsonIgnore]
    public bool IsSet => Key != 0;

    public ShortcutBinding Clone() => new() { Id = Id, Enabled = Enabled, Modifiers = Modifiers, Key = Key };
}

public static class Shortcuts
{
    public const int VkJ = 0x4A;

    /// <summary>Known shortcuts with their defaults (quick note = Win+J; show/hide window has no default).</summary>
    public static IReadOnlyList<ShortcutBinding> Defaults { get; } =
    [
        new() { Id = ShortcutBinding.QuickNote, Enabled = true, Modifiers = HotkeyModifiers.Win, Key = VkJ },
        new() { Id = ShortcutBinding.ToggleWindow, Enabled = true, Modifiers = HotkeyModifiers.None, Key = 0 },
    ];

    public static ShortcutBinding Default(string id) => Defaults.First(d => d.Id == id).Clone();

    /// <summary>Keeps one binding per known id (adding missing ones with defaults) and drops invalid combinations.</summary>
    public static List<ShortcutBinding> Normalize(List<ShortcutBinding>? list)
    {
        var result = new List<ShortcutBinding>();
        foreach (var d in Defaults)
        {
            var s = list?.FirstOrDefault(x => x.Id == d.Id)?.Clone() ?? d.Clone();
            if (s.IsSet && Validate(s.Modifiers, s.Key) is not null)
            {
                s.Modifiers = d.Modifiers;
                s.Key = d.Key;
            }
            result.Add(s);
        }
        return result;
    }

    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    /// <summary>Null when valid, otherwise a pt-BR message.</summary>
    public static string? Validate(HotkeyModifiers modifiers, int key)
    {
        if (key == 0 || IsModifierKey(key)) return "Pressione uma tecla além dos modificadores.";
        if (modifiers == HotkeyModifiers.None) return "Use pelo menos um modificador (Ctrl, Alt, Shift ou Win).";
        if (modifiers == HotkeyModifiers.Shift) return "Shift sozinho não serve: combine com Ctrl, Alt ou Win.";
        if (key is < 0x08 or > 0xFE) return "Tecla não suportada.";
        return null;
    }

    /// <summary>"Ctrl + Shift + K", "Win + J"; empty when not set.</summary>
    public static string Format(HotkeyModifiers modifiers, int key)
    {
        if (key == 0) return "";
        var parts = new List<string>();
        if (modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        if (modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        parts.Add(KeyName(key));
        return string.Join(" + ", parts);
    }

    public static string KeyName(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        0x20 => "Espaço",
        0x0D => "Enter",
        0x09 => "Tab",
        0x08 => "Backspace",
        0x2E => "Delete",
        0x2D => "Insert",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "Page Up",
        0x22 => "Page Down",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xC1 => "/",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        0x6A => "Num *",
        0x6B => "Num +",
        0x6D => "Num -",
        0x6E => "Num .",
        0x6F => "Num /",
        _ => $"0x{vk:X2}",
    };
}
