using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Usage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Pico semanal": highest weekly utilization per calendar week (last 8), from the usage samples.</summary>
public sealed partial class OverviewPage
{
    private const double PeaksHeight = 140;
    private const int PeakWeeks = 8;

    private readonly Grid _peaksChart = new() { Height = PeaksHeight + 22 };
    private readonly StackPanel _peaksLegend = new() { Orientation = Orientation.Horizontal, Spacing = 14 };
    private List<WeeklyPeakSlot> _peakSlots = [];

    private Border BuildWeeklyPeaksCard()
    {
        var panel = new StackPanel { Spacing = 12 };
        var title = new StackPanel { Spacing = 2 };
        title.Children.Add(Theme.Text("Pico semanal", "TitleTextStyle"));
        title.Children.Add(Theme.Text($"Maior uso do limite semanal em cada semana (últimas {PeakWeeks}), pela data em que a janela renovou.", "CaptionTextStyle"));
        panel.Children.Add(title);
        panel.Children.Add(_peaksChart);
        panel.Children.Add(_peaksLegend);
        _peaksChart.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1) DrawWeeklyPeaks();
        };
        return Theme.Card(panel, new Thickness(18, 14, 18, 14));
    }

    /// <summary>Reloads the peaks from the database and redraws.</summary>
    public void RenderWeeklyPeaks()
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            // a window ending in the oldest slot started up to 7 days before it
            var from = now.AddDays(-7 * (PeakWeeks + 1));
            var buckets = _db()?.LoadWeeklyPeakBuckets(from.ToUnixTimeMilliseconds()) ?? [];
            _peakSlots = WeeklyPeaks.Slots(WeeklyPeaks.MergeWindows(buckets), now, PeakWeeks);
        }
        catch (Exception ex)
        {
            Log.Error("weekly peaks failed", ex);
            _peakSlots = [];
        }
        DrawWeeklyPeaks();
    }

    private void DrawWeeklyPeaks()
    {
        _peaksChart.Children.Clear();
        _peaksLegend.Children.Clear();
        var width = _peaksChart.ActualWidth;
        if (width <= 40) return;
        var plotLeft = 36.0;
        var plotWidth = width - plotLeft - 8;
        var canvas = new Canvas { Height = PeaksHeight + 22 };

        foreach (var pct in new[] { 0, 50, 80, 100 })
        {
            var y = Y(pct);
            canvas.Children.Add(new Line
            {
                X1 = plotLeft, X2 = plotLeft + plotWidth, Y1 = y, Y2 = y,
                Stroke = pct == 0 ? Theme.Divider : Theme.GridLine,
                StrokeThickness = 1,
                StrokeDashArray = pct is 50 or 80 ? [3, 3] : null,
            });
            var label = new TextBlock { Text = $"{pct}%", FontSize = 10, Foreground = Theme.TextTertiary };
            Canvas.SetLeft(label, 0);
            Canvas.SetTop(label, y - 7);
            canvas.Children.Add(label);
        }

        var accounts = _accounts();
        var single = accounts.Count <= 1;
        var slots = _peakSlots;
        var any = false;
        if (slots.Count > 0)
        {
            var slotWidth = plotWidth / slots.Count;
            var barWidth = Math.Min(28, slotWidth * 0.7 / Math.Max(1, accounts.Count));
            var groupWidth = barWidth * Math.Max(1, accounts.Count);
            for (var i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                var slotLeft = plotLeft + slotWidth * i;
                var groupLeft = slotLeft + (slotWidth - groupWidth) / 2;
                for (var a = 0; a < accounts.Count; a++)
                {
                    if (!slot.Peaks.TryGetValue(accounts[a].Id, out var peak)) continue;
                    any = true;
                    var shown = Math.Clamp(peak, 0, 100);
                    var color = single
                        ? Theme.LevelColor((int)Math.Round(peak))
                        : ((SolidColorBrush)Theme.BrushFromHex(HoursView.Palette[a % HoursView.Palette.Length])).Color;
                    var x = groupLeft + barWidth * a;
                    var top = Y(shown);
                    var bar = new Rectangle
                    {
                        Width = Math.Max(2, barWidth - 2),
                        Height = Math.Max(2, Y(0) - top),
                        RadiusX = 3,
                        RadiusY = 3,
                        Fill = new SolidColorBrush(slot.Current ? Theme.WithAlpha(color, 0x99) : color),
                    };
                    Canvas.SetLeft(bar, x + 1);
                    Canvas.SetTop(bar, Y(0) - bar.Height);
                    canvas.Children.Add(bar);
                    if (barWidth >= 18)
                    {
                        var value = new TextBlock { Text = $"{Math.Round(peak)}", FontSize = 10, Foreground = Theme.TextSecondary };
                        value.Measure(new Size(100, 50));
                        Canvas.SetLeft(value, x + barWidth / 2 - value.DesiredSize.Width / 2);
                        Canvas.SetTop(value, Math.Max(0, top - 15));
                        canvas.Children.Add(value);
                    }
                }
                var text = slot.Current ? "atual" : WeekRange(slot);
                var label = new TextBlock { Text = text, FontSize = 10, Foreground = slot.Current ? Theme.TextSecondary : Theme.TextTertiary };
                label.Measure(new Size(200, 50));
                Canvas.SetLeft(label, slotLeft + slotWidth / 2 - label.DesiredSize.Width / 2);
                Canvas.SetTop(label, PeaksHeight + 6);
                canvas.Children.Add(label);
            }
        }
        _peaksChart.Children.Add(canvas);

        if (!single)
        {
            for (var a = 0; a < accounts.Count; a++)
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                item.Children.Add(new Rectangle
                {
                    Width = 10, Height = 10, RadiusX = 2, RadiusY = 2,
                    Fill = Theme.BrushFromHex(HoursView.Palette[a % HoursView.Palette.Length]),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                item.Children.Add(Theme.Text(accounts[a].Label, "CaptionTextStyle"));
                _peaksLegend.Children.Add(item);
            }
        }
        _peaksLegend.Visibility = single ? Visibility.Collapsed : Visibility.Visible;

        if (!any)
        {
            var empty = Theme.Text("Ainda não há semanas registradas — o pico aparece conforme o monitor atualiza.", "CaptionTextStyle");
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.Margin = new Thickness(0, 0, 0, 22);
            _peaksChart.Children.Add(empty);
        }

        static double Y(double pct) => 14 + (PeaksHeight - 14) * (1 - pct / 100.0);
    }

    /// <summary>"16–22/11" or "30/11–6/12".</summary>
    private static string WeekRange(WeeklyPeakSlot slot)
    {
        var s = slot.WeekStart;
        var e = slot.WeekEnd;
        return s.Month == e.Month ? $"{s.Day}–{e.Day}/{e.Month:00}" : $"{s.Day}/{s.Month:00}–{e.Day}/{e.Month:00}";
    }
}
