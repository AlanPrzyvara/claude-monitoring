using System.Globalization;

namespace ClaudeMonitoring.Core.Accounts;

/// <summary>Look of the floating window (backdrop, opacities, accent). Persisted in settings.json.</summary>
public sealed class AppearanceSettings
{
    public const string Acrylic = "acrylic";
    public const string Transparent = "transparent";
    public const string Mica = "mica";
    public const string Solid = "solid";

    public const string DefaultTint = "#15151A";
    public const string DefaultAccent = "#D97757";
    public const double DefaultBackgroundOpacity = 0.55;
    public const double MinContentOpacity = 0.3;

    public static readonly string[] Backdrops = [Acrylic, Transparent, Mica, Solid];

    /// <summary><see cref="Acrylic"/>, <see cref="Transparent"/>, <see cref="Mica"/> or <see cref="Solid"/>.</summary>
    public string Backdrop { get; set; } = Acrylic;

    /// <summary>0..1: how much the tint covers what is behind the window (ignored by <see cref="Solid"/>).</summary>
    public double BackgroundOpacity { get; set; } = DefaultBackgroundOpacity;

    /// <summary>Background tint, "#RRGGBB".</summary>
    public string TintColor { get; set; } = DefaultTint;

    /// <summary>0..1: 0 = cards are a faint sheen over the backdrop, 1 = opaque cards.</summary>
    public double CardOpacity { get; set; }

    /// <summary><see cref="MinContentOpacity"/>..1: opacity of the window content (text, rings, cards).</summary>
    public double ContentOpacity { get; set; } = 1;

    /// <summary>Accent colour, "#RRGGBB" (default Claude terracotta).</summary>
    public string AccentColor { get; set; } = DefaultAccent;

    /// <summary>Accent glow in the background and on the recommended card.</summary>
    public bool AccentEffects { get; set; } = true;

    public void Normalize()
    {
        if (!Backdrops.Contains(Backdrop)) Backdrop = Acrylic;
        BackgroundOpacity = Clamp01(BackgroundOpacity, DefaultBackgroundOpacity);
        CardOpacity = Clamp01(CardOpacity, 0);
        ContentOpacity = Math.Clamp(double.IsFinite(ContentOpacity) ? ContentOpacity : 1, MinContentOpacity, 1);
        TintColor = HexColor.Normalize(TintColor) ?? DefaultTint;
        AccentColor = HexColor.Normalize(AccentColor) ?? DefaultAccent;
    }

    public void ResetToDefaults()
    {
        var d = new AppearanceSettings();
        Backdrop = d.Backdrop;
        BackgroundOpacity = d.BackgroundOpacity;
        TintColor = d.TintColor;
        CardOpacity = d.CardOpacity;
        ContentOpacity = d.ContentOpacity;
        AccentColor = d.AccentColor;
        AccentEffects = d.AccentEffects;
    }

    private static double Clamp01(double v, double fallback) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : fallback;
}

/// <summary>"#RRGGBB" helpers.</summary>
public static class HexColor
{
    /// <summary>Parses "#RRGGBB" / "RRGGBB" (also "#AARRGGBB", alpha ignored).</summary>
    public static bool TryParse(string? text, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var h = text.Trim().TrimStart('#');
        if (h.Length == 8) h = h[2..];
        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        r = (byte)(v >> 16);
        g = (byte)(v >> 8);
        b = (byte)v;
        return true;
    }

    /// <summary>Canonical "#RRGGBB" (upper case) or null when invalid.</summary>
    public static string? Normalize(string? text) => TryParse(text, out var r, out var g, out var b) ? Format(r, g, b) : null;

    public static string Format(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";
}
