using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using ClaudeMonitoring.App.Interop;
using ClaudeMonitoring.Core.Usage;

namespace ClaudeMonitoring.App.Services;

/// <summary>
/// Draws the dynamic tray icon at the exact notification-area size (16/20/24/32 px depending on DPI):
/// a rounded badge filled with the session threshold colour, the session % in dark bold digits fitted to the
/// pixel grid, and a thin weekly progress bar along the bottom. A filled badge with dark text reads well on
/// both light and dark taskbars.
/// </summary>
public static class TrayIconRenderer
{
    private static readonly Color Ink = Color.FromArgb(255, 22, 18, 16);
    private static readonly Color StaleFill = Color.FromArgb(255, 150, 150, 158);
    private static readonly Color EmptyFill = Color.FromArgb(255, 217, 119, 87); // brand accent while there is no data

    /// <summary>Creates an icon at the current tray size. The caller owns it and must call <see cref="Destroy"/>.</summary>
    public static Icon Render(int? sessionPercent, int? weeklyPercent, bool dimmed)
    {
        using var bmp = RenderBitmap(NativeMethods.SmallIconSize(), sessionPercent, weeklyPercent, dimmed);
        return Icon.FromHandle(bmp.GetHicon());
    }

    /// <summary>Renders the icon bitmap at <paramref name="size"/> px (also used to preview the design).</summary>
    public static Bitmap RenderBitmap(int size, int? sessionPercent, int? weeklyPercent, bool dimmed)
    {
        size = Math.Clamp(size, 16, 64);
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        Color fill;
        if (sessionPercent is null) fill = EmptyFill;
        else if (dimmed) fill = StaleFill;
        else
        {
            var (r, gg, b) = UsageMath.ColorFor(UsageMath.LevelFor(Math.Max(0, sessionPercent.Value)));
            fill = Color.FromArgb(255, r, gg, b);
        }

        // badge
        var radius = Math.Max(3f, size * 0.26f);
        var rect = new RectangleF(0.5f, 0.5f, size - 1f, size - 1f);
        using (var path = RoundedRect(rect, radius))
        using (var brush = new LinearGradientBrush(new RectangleF(0, 0, size, size), Lighten(fill, 0.18), fill, LinearGradientMode.Vertical))
        using (var outline = new Pen(Darken(fill, 0.35), Math.Max(1f, size / 24f)))
        {
            g.FillPath(brush, path);
            g.DrawPath(outline, path);
        }

        // weekly bar along the bottom
        // at 16 px there is no room for both: the session number wins
        var hasBar = weeklyPercent is not null && sessionPercent is not null && size >= 20;
        var barH = hasBar ? Math.Max(2, (int)Math.Round(size / 9.0)) : 0;
        var barMargin = Math.Max(2, (int)Math.Round(size / 6.0));
        var barY = size - barMargin / 2 - barH - Math.Max(1, size / 16);
        if (hasBar)
        {
            var w = Math.Clamp(weeklyPercent!.Value, 0, 100);
            var barW = size - 2 * barMargin;
            using var track = new SolidBrush(Color.FromArgb(70, Ink));
            using var fillBrush = new SolidBrush(Color.FromArgb(225, Ink));
            g.SmoothingMode = SmoothingMode.None;
            g.FillRectangle(track, barMargin, barY, barW, barH);
            var filled = (int)Math.Round(barW * w / 100.0);
            if (w > 0) filled = Math.Max(1, filled);
            g.FillRectangle(fillBrush, barMargin, barY, filled, barH);
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        // no data yet: a short dash
        if (sessionPercent is null)
        {
            var dashW = (int)Math.Round(size * 0.44);
            var dashH = Math.Max(2, (int)Math.Round(size / 8.0));
            using var ink = new SolidBrush(Ink);
            g.SmoothingMode = SmoothingMode.None;
            g.FillRectangle(ink, (size - dashW) / 2, (size - dashH) / 2, dashW, dashH);
            return bmp;
        }

        // number
        var text = sessionPercent.Value >= 100 ? "!" : sessionPercent.Value.ToString();
        var pad = size <= 16 ? 1.5f : size * 0.12f;
        var top = size <= 20 ? 1.5f : size * 0.12f;
        var bottom = hasBar ? barY - Math.Max(1.5f, size / 14f) : size - top;
        DrawFitted(g, text, new RectangleF(pad, top, size - 2 * pad, bottom - top), Ink, size);
        return bmp;
    }

    /// <summary>Draws <paramref name="text"/> as a path scaled to fit the box (glyph bounds, not font metrics), pixel-snapped.</summary>
    private static void DrawFitted(Graphics g, string text, RectangleF box, Color color, int size)
    {
        using var family = PickFamily();
        using var path = new GraphicsPath();
        using (var fmt = StringFormat.GenericTypographic)
        {
            path.AddString(text, family, (int)FontStyle.Bold, 100f, PointF.Empty, fmt);
        }
        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        // digits: limit height to the box and width to the box; keep the aspect ratio
        var scale = Math.Min(box.Width / bounds.Width, box.Height / bounds.Height);
        if (text.Length == 1 && text != "!") scale = Math.Min(scale, box.Height / bounds.Height * 0.95f);
        var w = bounds.Width * scale;
        var h = bounds.Height * scale;
        var x = box.X + (box.Width - w) / 2;
        var y = box.Y + (box.Height - h) / 2;
        if (size <= 24)
        {
            // snap the glyph box to whole pixels so stems stay crisp at small sizes
            y = MathF.Round(y);
            h = MathF.Round(h);
            scale = h / bounds.Height;
            w = bounds.Width * scale;
            x = MathF.Round(box.X + (box.Width - w) / 2);
        }
        using var m = new Matrix();
        m.Translate(x, y);
        m.Scale(scale, scale);
        m.Translate(-bounds.X, -bounds.Y);
        path.Transform(m);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static FontFamily PickFamily()
    {
        foreach (var name in new[] { "Segoe UI Variable Display", "Segoe UI" })
        {
            try
            {
                return new FontFamily(name);
            }
            catch (ArgumentException)
            {
                // not installed
            }
        }
        return new FontFamily(GenericFontFamilies.SansSerif);
    }

    private static Color Lighten(Color c, double t) => Color.FromArgb(c.A,
        (int)(c.R + (255 - c.R) * t), (int)(c.G + (255 - c.G) * t), (int)(c.B + (255 - c.B) * t));

    private static Color Darken(Color c, double t) => Color.FromArgb(c.A,
        (int)(c.R * (1 - t)), (int)(c.G * (1 - t)), (int)(c.B * (1 - t)));

    public static void Destroy(Icon? icon)
    {
        if (icon is null) return;
        var handle = icon.Handle;
        icon.Dispose();
        NativeMethods.DestroyIcon(handle);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
