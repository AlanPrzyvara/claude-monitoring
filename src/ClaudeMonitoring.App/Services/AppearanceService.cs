using ClaudeMonitoring.Core.Accounts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ClaudeMonitoring.App.Services;

/// <summary>
/// Applies <see cref="AppearanceSettings"/> to the shared brushes of the design system. Brush instances are
/// mutated in place, so every element already using them updates live (cards, accent, glow, controls).
/// </summary>
internal static class AppearanceService
{
    private static readonly Color White = Color.FromArgb(255, 255, 255, 255);
    private static readonly Color Black = Color.FromArgb(255, 0, 0, 0);
    private static readonly Color CardBase = Color.FromArgb(255, 0x26, 0x26, 0x2D);

    public static Color Parse(string? hex, Color fallback) =>
        Core.Accounts.HexColor.TryParse(hex, out var r, out var g, out var b) ? Color.FromArgb(255, r, g, b) : fallback;

    public static string ToHex(Color c) => Core.Accounts.HexColor.Format(c.R, c.G, c.B);

    public static void ApplyResources(AppearanceSettings a)
    {
        var accent = Parse(a.AccentColor, Color.FromArgb(255, 0xD9, 0x77, 0x57));
        ApplyAccent(accent, a.AccentEffects);
        ApplyCards(a.CardOpacity, accent, a.AccentEffects);
    }

    private static void SetSolid(string key, Color c)
    {
        if (Application.Current.Resources.TryGetValue(key, out var o) && o is SolidColorBrush b) b.Color = c;
    }

    private static void SetStops(string key, params Color[] colors)
    {
        if (!Application.Current.Resources.TryGetValue(key, out var o) || o is not GradientBrush g) return;
        for (var i = 0; i < g.GradientStops.Count && i < colors.Length; i++) g.GradientStops[i].Color = colors[i];
    }

    private static void ApplyAccent(Color accent, bool effects)
    {
        var light = Theme.Mix(accent, White, 0.28);
        SetSolid("AccentBrush", accent);
        SetSolid("AccentSoftBrush", Theme.WithAlpha(accent, 0x2E));
        SetSolid("AccentTextBrush", Theme.Mix(accent, White, 0.35));
        SetStops("LogoBrush", light, Theme.Mix(accent, Black, 0.1));
        SetStops("RecommendedStrokeBrush",
            Theme.WithAlpha(light, effects ? (byte)0xE6 : (byte)0x55),
            Theme.WithAlpha(accent, effects ? (byte)0x66 : (byte)0x22),
            Theme.WithAlpha(accent, effects ? (byte)0x1F : (byte)0x0A));
        SetStops("AccentGlowBrush", Theme.WithAlpha(accent, effects ? (byte)0x3A : (byte)0), Theme.WithAlpha(accent, effects ? (byte)0x12 : (byte)0), Theme.WithAlpha(accent, 0));

        // WinUI accent brushes (checkboxes, accent buttons, focus) — dark theme uses the lighter variants
        var fill = Theme.Mix(accent, White, 0.12);
        SetSolid("AccentFillColorDefaultBrush", fill);
        SetSolid("AccentFillColorSecondaryBrush", Theme.WithAlpha(fill, 0xE6));
        SetSolid("AccentFillColorTertiaryBrush", Theme.WithAlpha(fill, 0xCC));
        SetSolid("AccentTextFillColorPrimaryBrush", Theme.Mix(accent, White, 0.4));
        SetSolid("AccentTextFillColorSecondaryBrush", Theme.Mix(accent, White, 0.4));
        SetSolid("AccentTextFillColorTertiaryBrush", Theme.Mix(accent, White, 0.2));
        foreach (var (key, color) in new[]
                 {
                     ("SystemAccentColor", accent), ("SystemAccentColorLight1", Theme.Mix(accent, White, 0.08)),
                     ("SystemAccentColorLight2", fill), ("SystemAccentColorLight3", Theme.Mix(accent, White, 0.4)),
                     ("SystemAccentColorDark1", Theme.Mix(accent, Black, 0.1)), ("SystemAccentColorDark2", Theme.Mix(accent, Black, 0.22)),
                     ("SystemAccentColorDark3", Theme.Mix(accent, Black, 0.35)),
                 })
        {
            Application.Current.Resources[key] = color;
        }
    }

    /// <summary>Card fill = faint white sheen composited over a dark card colour of the chosen opacity.</summary>
    private static void ApplyCards(double opacity, Color accent, bool effects)
    {
        SetStops("CardSheenBrush", Over(White, 0x12 / 255.0, CardBase, opacity), Over(White, 0x07 / 255.0, CardBase, opacity));
        var tint = effects ? accent : White;
        SetStops("RecommendedFillBrush",
            Over(tint, effects ? 0x24 / 255.0 : 0x14 / 255.0, CardBase, opacity),
            Over(tint, effects ? 0x0A / 255.0 : 0x07 / 255.0, CardBase, opacity));
    }

    /// <summary>Single colour equivalent to <paramref name="top"/>@topAlpha over <paramref name="bottom"/>@bottomAlpha.</summary>
    private static Color Over(Color top, double topAlpha, Color bottom, double bottomAlpha)
    {
        var a = topAlpha + bottomAlpha * (1 - topAlpha);
        if (a <= 0) return Color.FromArgb(0, 0, 0, 0);
        byte Ch(byte t, byte b) => (byte)Math.Round((t * topAlpha + b * bottomAlpha * (1 - topAlpha)) / a);
        return Color.FromArgb((byte)Math.Round(a * 255), Ch(top.R, bottom.R), Ch(top.G, bottom.G), Ch(top.B, bottom.B));
    }
}
