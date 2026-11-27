using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using ClaudeMonitoring.App.Interop;
using ClaudeMonitoring.Core.Usage;

namespace ClaudeMonitoring.App.Services;

/// <summary>Draws the dynamic tray icon: session % number coloured by threshold over a weekly mini bar.</summary>
public static class TrayIconRenderer
{
    /// <summary>Creates an icon. The caller owns it and must call <see cref="Destroy"/> when replaced.</summary>
    public static Icon Render(int? sessionPercent, int? weeklyPercent, bool dimmed)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            using (var bg = new SolidBrush(Color.FromArgb(255, 31, 31, 36)))
            using (var path = RoundedRect(new RectangleF(0, 0, size - 1, size - 1), 7))
            {
                g.FillPath(bg, path);
            }

            if (sessionPercent is null)
            {
                using var pen = new Pen(Color.FromArgb(150, 255, 255, 255), 3.5f);
                g.DrawEllipse(pen, 7, 7, size - 15, size - 15);
                return ToIcon(bmp);
            }

            var pct = Math.Max(0, sessionPercent.Value);
            var (r, gg, b) = UsageMath.ColorFor(UsageMath.LevelFor(pct));
            var alpha = dimmed ? 140 : 255;
            var text = pct >= 100 ? "!!" : pct.ToString();
            var fontSize = text.Length >= 2 ? 17f : 20f;
            using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb(alpha, r, gg, b));
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, brush, new RectangleF(-2, -3, size + 4, size - 2), fmt);

            if (weeklyPercent is { } w)
            {
                var (wr, wg, wb) = UsageMath.ColorFor(UsageMath.LevelFor(w));
                using var track = new SolidBrush(Color.FromArgb(70, 255, 255, 255));
                using var fill = new SolidBrush(Color.FromArgb(alpha, wr, wg, wb));
                const float x = 5, y = size - 7, width = size - 10, h = 3.5f;
                g.FillRectangle(track, x, y, width, h);
                g.FillRectangle(fill, x, y, width * Math.Clamp(w, 0, 100) / 100f, h);
            }
        }
        return ToIcon(bmp);
    }

    private static Icon ToIcon(Bitmap bmp)
    {
        var handle = bmp.GetHicon();
        return Icon.FromHandle(handle);
    }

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
