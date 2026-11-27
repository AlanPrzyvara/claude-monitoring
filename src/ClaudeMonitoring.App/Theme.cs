using ClaudeMonitoring.Core.Usage;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ClaudeMonitoring.App;

/// <summary>Typed access to the design system in App.xaml plus small factories for code-built views.</summary>
internal static class Theme
{
    private static ResourceDictionary R => Application.Current.Resources;

    public static T Get<T>(string key) => (T)R[key];

    public static Brush TextPrimary => Get<Brush>("TextPrimaryBrush");
    public static Brush TextSecondary => Get<Brush>("TextSecondaryBrush");
    public static Brush TextTertiary => Get<Brush>("TextTertiaryBrush");
    public static Brush Warning => Get<Brush>("WarningTextBrush");
    public static Brush Error => Get<Brush>("ErrorTextBrush");
    public static Brush Success => Get<Brush>("SuccessTextBrush");
    public static Brush Accent => Get<Brush>("AccentBrush");
    public static Brush AccentSoft => Get<Brush>("AccentSoftBrush");
    public static Brush WarningSoft => Get<Brush>("WarningSoftBrush");
    public static Brush Divider => Get<Brush>("DividerBrush");
    public static Brush Track => Get<Brush>("TrackBrush");
    public static Brush GridLine => Get<Brush>("GridLineBrush");
    public static Brush CardFill => Get<Brush>("CardFillBrush");
    public static Brush CardSheen => Get<Brush>("CardSheenBrush");
    public static Brush CardStroke => Get<Brush>("CardStrokeBrush");
    public static Brush SubtleHover => Get<Brush>("SubtleFillHoverBrush");
    public static Brush SubtlePressed => Get<Brush>("SubtleFillPressedBrush");
    public static Brush RecommendedStroke => Get<Brush>("RecommendedStrokeBrush");
    public static Brush RecommendedFill => Get<Brush>("RecommendedFillBrush");
    public static Brush Transparent { get; } = new SolidColorBrush(Colors.Transparent);

    public static FontFamily TextFont => Get<FontFamily>("TextFont");
    public static FontFamily DisplayFont => Get<FontFamily>("DisplayFont");
    public static FontFamily IconFont => Get<FontFamily>("IconFont");

    public static Style Style(string key) => Get<Style>(key);

    /// <summary>Threshold colour (green/yellow/red from <see cref="UsageMath"/>).</summary>
    public static Color LevelColor(int percent)
    {
        var (r, g, b) = UsageMath.ColorFor(UsageMath.LevelFor(Math.Max(0, percent)));
        return Color.FromArgb(255, r, g, b);
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    public static SolidColorBrush BrushFromHex(string hex)
    {
        var h = hex.TrimStart('#');
        return new SolidColorBrush(Color.FromArgb(255,
            Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16)));
    }

    // ---------- factories ----------

    public static TextBlock Text(string text, string style = "BodyTextStyle") => new() { Text = text, Style = Style(style) };

    public static FontIcon Icon(string glyph, double size = 12, Brush? foreground = null)
    {
        var icon = new FontIcon { Glyph = glyph, FontFamily = IconFont, FontSize = size };
        if (foreground is not null) icon.Foreground = foreground;
        return icon;
    }

    public static Button IconButton(string glyph, string tooltip, double glyphSize = 12)
    {
        var b = new Button { Style = Style("IconButtonStyle"), Content = Icon(glyph, glyphSize) };
        ToolTipService.SetToolTip(b, tooltip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, tooltip);
        return b;
    }

    public static Border Chip(string text, Brush background, Brush foreground, string? glyph = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (glyph is not null) panel.Children.Add(Icon(glyph, 9, foreground));
        panel.Children.Add(new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = foreground, FontFamily = TextFont });
        return new Border { Style = Style("ChipBorderStyle"), Background = background, Child = panel };
    }

    public static Border Card(UIElement child, Thickness? padding = null)
    {
        var b = new Border { Style = Style("CardBorderStyle"), Child = child };
        if (padding is { } p) b.Padding = p;
        return b;
    }

    /// <summary>Segmented control: equal-width toggle segments in a rounded track.</summary>
    public static (Border Track, List<ToggleButton> Items) Segmented(string[] labels, int selected, Action<int> onSelect, bool stretch = true, double[]? weights = null)
    {
        var grid = new Grid { ColumnSpacing = 2 };
        var items = new List<ToggleButton>();
        var state = new SegmentState();
        var i = 0;
        foreach (var label in labels)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = stretch ? new GridLength(weights?[i] ?? 1, GridUnitType.Star) : GridLength.Auto });
            var index = i;
            var t = new ToggleButton { Style = Style("SegmentToggleStyle"), Content = label, IsChecked = i == selected, Tag = state };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(t, label);
            // Checked covers mouse, keyboard and UI Automation; Click only re-selects the current segment.
            t.Checked += (_, _) =>
            {
                if (state.Syncing) return;
                state.Syncing = true;
                foreach (var other in items) other.IsChecked = ReferenceEquals(other, t);
                state.Syncing = false;
                state.JustSelected = true;
                onSelect(index);
            };
            t.Unchecked += (_, _) =>
            {
                if (state.Syncing) return;
                state.Syncing = true;
                t.IsChecked = true; // a segment cannot be turned off
                state.Syncing = false;
            };
            t.Click += (_, _) =>
            {
                if (state.JustSelected)
                {
                    state.JustSelected = false;
                    return;
                }
                onSelect(index);
            };
            Grid.SetColumn(t, i);
            grid.Children.Add(t);
            items.Add(t);
            i++;
        }
        var track = new Border { Style = Style("SegmentTrackStyle"), Child = grid };
        if (!stretch) track.HorizontalAlignment = HorizontalAlignment.Left;
        return (track, items);
    }

    /// <summary>Changes the selected segment without raising the selection callback.</summary>
    public static void Select(List<ToggleButton> items, int index)
    {
        var state = items.Count > 0 ? items[0].Tag as SegmentState : null;
        if (state is not null) state.Syncing = true;
        for (var i = 0; i < items.Count; i++) items[i].IsChecked = i == index;
        if (state is not null) state.Syncing = false;
    }

    private sealed class SegmentState
    {
        public bool Syncing { get; set; }
        public bool JustSelected { get; set; }
    }
}
