using System.Collections.Specialized;
using System.Globalization;
using ClaudeMonitoring.App.Controls;
using ClaudeMonitoring.App.ViewModels;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Storage;
using ClaudeMonitoring.Core.Usage;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Visão geral": large account cards (same view models as the widget) and the usage history chart.</summary>
public sealed partial class OverviewPage : UserControl
{
    private const double ChartHeight = 200;
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly MainViewModel _vm;
    private readonly Func<Database?> _db;
    private readonly Func<IReadOnlyList<Core.Accounts.AccountConfig>> _accounts;
    private readonly Grid _cards = new() { ColumnSpacing = 12, RowSpacing = 12 };
    private readonly Grid _chart = new() { Height = ChartHeight + 22 };
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 14 };
    private readonly List<ToggleButtonRef> _range = [];
    private int _days = 7;
    private bool _weekly;
    // samples of the selected range, read off the UI thread when the range changes or the page is shown; resizing
    // and "Sessão"/"Semana" only redraw them
    private List<UsageSampleRow>? _samples;
    private DateTimeOffset _samplesFrom;
    private DateTimeOffset _samplesTo;
    private int _samplesRequest;

    private sealed record ToggleButtonRef(Microsoft.UI.Xaml.Controls.Primitives.ToggleButton Button);

    public OverviewPage(MainViewModel vm, Func<Database?> db, Func<IReadOnlyList<Core.Accounts.AccountConfig>> accounts)
    {
        _vm = vm;
        _db = db;
        _accounts = accounts;
        var root = new StackPanel { Spacing = 16 };
        root.Children.Add(_cards);

        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel { Spacing = 2 };
        title.Children.Add(Theme.Text("Histórico de uso", "TitleTextStyle"));
        title.Children.Add(Theme.Text("Amostras registradas a cada atualização do monitor.", "CaptionTextStyle"));
        head.Children.Add(title);
        var (which, _) = Theme.Segmented(["Sessão", "Semana"], 0, i => { _weekly = i == 1; DrawChart(); }, stretch: false);
        which.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(which, 1);
        head.Children.Add(which);
        var (range, _) = Theme.Segmented(["24 h", "7 dias", "30 dias"], 1, i => { _days = i switch { 0 => 1, 2 => 30, _ => 7 }; ReloadChart(); }, stretch: false);
        range.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(range, 2);
        head.Children.Add(range);

        var chartPanel = new StackPanel { Spacing = 12 };
        chartPanel.Children.Add(head);
        chartPanel.Children.Add(_chart);
        chartPanel.Children.Add(_legend);
        root.Children.Add(Theme.Card(chartPanel, new Thickness(18, 14, 18, 14)));
        root.Children.Add(BuildWeeklyPeaksCard());
        Content = root;

        SizeChanged += (_, e) =>
        {
            if ((e.PreviousSize.Width < 1000) != (e.NewSize.Width < 1000)) BuildCards();
        };
        _chart.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1) DrawChart();
        };
        // the account list lives as long as the app: subscribed only while shown, so a closed dashboard is not kept alive
        Loaded += (_, _) =>
        {
            _vm.Accounts.CollectionChanged += OnAccountsChanged;
            BuildCards();
            ReloadChart();
            RenderWeeklyPeaks();
        };
        Unloaded += (_, _) => _vm.Accounts.CollectionChanged -= OnAccountsChanged;
    }

    private void OnAccountsChanged(object? sender, NotifyCollectionChangedEventArgs e) => BuildCards();

    // ---------- account cards (bound to the same view models as the widget) ----------

    private void BuildCards()
    {
        _cards.Children.Clear();
        _cards.ColumnDefinitions.Clear();
        _cards.RowDefinitions.Clear();
        var n = _vm.Accounts.Count;
        var cols = Math.Clamp(n, 1, ActualWidth is > 0 and < 1000 ? 1 : 2);
        for (var c = 0; c < cols; c++) _cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < n; i++)
        {
            if (i % cols == 0) _cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var card = Card(_vm.Accounts[i]);
            Grid.SetRow(card, i / cols);
            Grid.SetColumn(card, i % cols);
            _cards.Children.Add(card);
        }
    }

    private static void Bind(FrameworkElement target, DependencyProperty dp, object source, string path) =>
        target.SetBinding(dp, new Binding { Source = source, Path = new PropertyPath(path), Mode = BindingMode.OneWay });

    private static Border Card(AccountCardViewModel vm)
    {
        var panel = new StackPanel { Spacing = 16 };
        var top = new Grid { ColumnSpacing = 8 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = Theme.Text("", "TitleTextStyle");
        name.FontSize = 16;
        Bind(name, TextBlock.TextProperty, vm, nameof(vm.Label));
        top.Children.Add(name);
        var rec = Theme.Chip("recomendada", Theme.AccentSoft, Theme.Get<Brush>("AccentTextBrush"), "\uE735");
        Bind(rec, VisibilityProperty, vm, nameof(vm.RecommendedVisibility));
        Grid.SetColumn(rec, 1);
        top.Children.Add(rec);
        var stale = Theme.Chip("sem conexão", Theme.WarningSoft, Theme.Warning, "\uE7BA");
        Bind(stale, VisibilityProperty, vm, nameof(vm.StaleVisibility));
        Grid.SetColumn(stale, 2);
        top.Children.Add(stale);
        panel.Children.Add(top);

        var rings = new Grid { ColumnSpacing = 16 };
        rings.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rings.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Bind(rings, VisibilityProperty, vm, nameof(vm.RingsVisibility));
        rings.Children.Add(Block(vm, "Sessão", "Janela de 5 horas", nameof(vm.SessionPercent), nameof(vm.SessionReset), nameof(vm.SessionForecast), nameof(vm.SessionForecastVisibility)));
        var week = Block(vm, "Semana", "Limite semanal", nameof(vm.WeeklyPercent), nameof(vm.WeeklyReset), nameof(vm.WeeklyForecast), nameof(vm.WeeklyForecastVisibility));
        Grid.SetColumn(week, 1);
        rings.Children.Add(week);
        panel.Children.Add(rings);

        var status = Theme.Text("", "CaptionTextStyle");
        status.TextWrapping = TextWrapping.Wrap;
        Bind(status, TextBlock.TextProperty, vm, nameof(vm.StatusText));
        Bind(status, VisibilityProperty, vm, nameof(vm.StatusVisibility));
        panel.Children.Add(status);

        var card = Theme.Card(panel, new Thickness(20, 16, 20, 18));
        Bind(card, Border.BackgroundProperty, vm, nameof(vm.CardBackground));
        Bind(card, Border.BorderBrushProperty, vm, nameof(vm.BorderBrush));
        return card;
    }

    private static Grid Block(AccountCardViewModel vm, string title, string subtitle, string percentPath, string resetPath, string forecastPath, string forecastVisibilityPath)
    {
        var p = new Grid { ColumnSpacing = 16 };
        p.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        p.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var ring = new UsageRing(92);
        Bind(ring, UsageRing.PercentProperty, vm, percentPath);
        Bind(ring, UsageRing.DimmedProperty, vm, nameof(vm.IsStale));
        p.Children.Add(ring);
        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        var t = Theme.Text(title, "TitleTextStyle");
        t.FontSize = 15;
        text.Children.Add(t);
        var sub = Theme.Text(subtitle, "TertiaryCaptionTextStyle");
        sub.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(sub);
        var reset = Theme.Text("", "CaptionTextStyle");
        reset.FontSize = 12;
        Bind(reset, TextBlock.TextProperty, vm, resetPath);
        text.Children.Add(reset);
        var forecast = Theme.Text("", "CaptionTextStyle");
        forecast.FontSize = 12;
        forecast.Foreground = Theme.Warning;
        Bind(forecast, TextBlock.TextProperty, vm, forecastPath);
        Bind(forecast, VisibilityProperty, vm, forecastVisibilityPath);
        text.Children.Add(forecast);
        p.Children.Add(text);
        return p;
    }

    // ---------- history chart ----------

    /// <summary>Reads the samples of the selected range (off the UI thread) and redraws.</summary>
    public async void ReloadChart()
    {
        var request = ++_samplesRequest;
        var now = DateTimeOffset.UtcNow;
        var from = now.AddDays(-_days);
        var db = _db();
        List<UsageSampleRow> samples;
        try
        {
            samples = db is null ? [] : await Task.Run(() => db.LoadUsageSamples(from.ToUnixTimeMilliseconds()));
        }
        catch (Exception ex)
        {
            Log.Error("usage history failed", ex);
            samples = [];
        }
        if (request != _samplesRequest) return;
        _samples = samples;
        _samplesFrom = from;
        _samplesTo = now;
        DrawChart();
    }

    private void DrawChart()
    {
        // not read yet: draw nothing rather than flash "no samples"
        if (_samples is not { } samples) return;
        _chart.Children.Clear();
        _legend.Children.Clear();
        var width = _chart.ActualWidth;
        if (width <= 40) return;
        var plotLeft = 36.0;
        var plotWidth = width - plotLeft - 8;
        var now = _samplesTo;
        var from = _samplesFrom;
        var fromMs = from.ToUnixTimeMilliseconds();
        var toMs = now.ToUnixTimeMilliseconds();

        var canvas = new Canvas { Height = ChartHeight + 22 };
        // gridlines 0/50/80/100 %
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
        // x labels
        var ticks = _days == 1 ? 6 : _days == 7 ? 7 : 6;
        for (var i = 0; i <= ticks; i++)
        {
            var t = from + (now - from) * i / ticks;
            var x = plotLeft + plotWidth * i / ticks;
            var text = _days == 1 ? t.ToLocalTime().ToString("HH:mm", PtBr) : t.ToLocalTime().ToString("ddd dd", PtBr).Replace(".", "");
            var label = new TextBlock { Text = text, FontSize = 10, Foreground = Theme.TextTertiary };
            label.Measure(new Size(200, 50));
            Canvas.SetLeft(label, Math.Clamp(x - label.DesiredSize.Width / 2, plotLeft - 4, plotLeft + plotWidth - label.DesiredSize.Width));
            Canvas.SetTop(label, ChartHeight + 6);
            canvas.Children.Add(label);
        }

        var accounts = _accounts();
        var any = false;
        for (var a = 0; a < accounts.Count; a++)
        {
            var color = (SolidColorBrush)Theme.BrushFromHex(HoursView.Palette[a % HoursView.Palette.Length]);
            var id = accounts[a].Id;
            var points = samples.Where(s => s.Account == id)
                .Select(s => (s.Ts, Pct: _weekly ? s.WeeklyPct : s.SessionPct))
                .Where(s => s.Pct is not null)
                .Select(s => (s.Ts, Pct: s.Pct!.Value))
                .ToList();
            if (points.Count > 0) any = true;
            var line = new Polyline { Stroke = color, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            var area = new Polygon { Fill = new SolidColorBrush(Theme.WithAlpha(color.Color, 0x22)) };
            // ~2 points per pixel column instead of every sample (17k for 30 days)
            foreach (var (ts, pct) in ChartPoints.Downsample(points, fromMs, toMs, (int)plotWidth))
            {
                var x = plotLeft + plotWidth * (ts - fromMs) / (double)(toMs - fromMs);
                line.Points.Add(new Point(x, Y(Math.Min(pct, 100))));
            }
            if (line.Points.Count > 1)
            {
                area.Points.Add(new Point(line.Points[0].X, Y(0)));
                foreach (var p in line.Points) area.Points.Add(p);
                area.Points.Add(new Point(line.Points[^1].X, Y(0)));
                canvas.Children.Add(area);
            }
            canvas.Children.Add(line);
            if (points.Count == 1)
            {
                var dot = new Ellipse { Width = 6, Height = 6, Fill = color };
                Canvas.SetLeft(dot, line.Points[0].X - 3);
                Canvas.SetTop(dot, line.Points[0].Y - 3);
                canvas.Children.Add(dot);
            }

            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            item.Children.Add(new Rectangle { Width = 14, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = color, VerticalAlignment = VerticalAlignment.Center });
            var last = points.Count > 0 ? $" · agora {Math.Round(points[^1].Pct)}%" : "";
            item.Children.Add(Theme.Text(accounts[a].Label + last, "CaptionTextStyle"));
            _legend.Children.Add(item);
        }
        _chart.Children.Add(canvas);
        if (!any)
        {
            var empty = Theme.Text("Ainda não há amostras neste período — elas aparecem conforme o monitor atualiza.", "CaptionTextStyle");
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.Margin = new Thickness(0, 0, 0, 22);
            _chart.Children.Add(empty);
        }

        static double Y(double pct) => 4 + (ChartHeight - 4) * (1 - pct / 100.0);
    }
}
