using System.Globalization;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Hours;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Horas" tab: period selector, total, stacked bar chart per account and project list.</summary>
public sealed partial class HoursView : UserControl
{
    /// <summary>Width of the drawer content (floating window width minus its padding).</summary>
    public const double ViewWidth = 348;
    private const double ChartHeight = 92;
    private const double AxisHeight = 16;
    private const double ScaleColumnWidth = 30;
    private const double PillWidth = 72;

    public static readonly string[] Palette = ["#7AA8FF", "#C79BFF", "#FFAE6B", "#5DD3C6", "#FF86BC", "#E6CB55"];

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly HoursService _hours;
    private readonly Func<IReadOnlyList<AccountConfig>> _accounts;
    private List<ToggleButton> _kindButtons = [];
    private readonly TextBlock _periodTitle = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _total = new();
    private readonly TextBlock _subtotal = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 6) };
    private readonly StackPanel _importing = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Grid _chart = new() { Height = ChartHeight + AxisHeight };
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _projectFilter = new()
    {
        FontSize = 12,
        MinWidth = 0,
        MaxWidth = 168,
        MinHeight = 0,
        Height = 28,
        Padding = new Thickness(10, 0, 6, 0),
        CornerRadius = new CornerRadius(6),
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly StackPanel _projectList = new() { Spacing = 1 };
    private readonly Grid _customRange = new() { ColumnSpacing = 8, Visibility = Visibility.Collapsed };
    private readonly CalendarDatePicker _customFrom = NewDatePicker();
    private readonly CalendarDatePicker _customTo = NewDatePicker();
    private readonly HashSet<string> _hiddenAccounts = [];
    private readonly HashSet<int> _selectedColumns = [];
    private readonly HashSet<string> _expandedProjects = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, string> _projectColors = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _customColors = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What the screen shows (report + view state): a reload that changes nothing does not rebuild it.</summary>
    private string? _renderedKey;
    private ReportPeriod _period = ReportPeriod.DayOf(DateTime.Today);
    private string? _project;
    private HoursReport? _report;
    private bool _suppressFilterEvent;
    private int _reloadVersion;
    private DateTime _lastReload = DateTime.MinValue;
    private bool _reloadQueued;

    /// <param name="width">fixed width (drawer) or null to stretch (dashboard)</param>
    public HoursView(HoursService hours, Func<IReadOnlyList<AccountConfig>> accounts, double? width = ViewWidth)
    {
        _hours = hours;
        _accounts = accounts;
        if (width is { } w) Width = w;
        else HorizontalAlignment = HorizontalAlignment.Stretch;
        _periodTitle.Style = Theme.Style("BodyStrongTextStyle");
        _total.Style = Theme.Style("DisplayTextStyle");
        _subtotal.Style = Theme.Style("CaptionTextStyle");
        Content = BuildLayout();
        _importing.Visibility = _hours.IsImporting ? Visibility.Visible : Visibility.Collapsed;
        // the hours service lives as long as the app: subscribed only while shown, so a closed dashboard is not kept alive
        Loaded += (_, _) =>
        {
            _hours.ImportingChanged += OnImportingChanged;
            _hours.DataChanged += OnDataChanged;
            _importing.Visibility = _hours.IsImporting ? Visibility.Visible : Visibility.Collapsed;
            _ = ReloadAsync();
        };
        Unloaded += (_, _) =>
        {
            _hours.ImportingChanged -= OnImportingChanged;
            _hours.DataChanged -= OnDataChanged;
        };
    }

    private void OnImportingChanged(bool importing) => DispatcherQueue?.TryEnqueue(() =>
        _importing.Visibility = importing ? Visibility.Visible : Visibility.Collapsed);

    private void OnDataChanged() => DispatcherQueue?.TryEnqueue(ReloadThrottled);

    private static CalendarDatePicker NewDatePicker() => new()
    {
        FontSize = 12,
        CornerRadius = new CornerRadius(6),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        DateFormat = "{day.integer}/{month.integer}/{year.full}",
    };

    private UIElement BuildLayout()
    {
        var root = new StackPanel { Spacing = 10 };

        // period kind (segmented)
        var (track, items) = Theme.Segmented(["Dia", "Semana", "Mês", "Personalizado"], 0,
            i => SetKind(i switch { 1 => PeriodKind.Week, 2 => PeriodKind.Month, 3 => PeriodKind.Custom, _ => PeriodKind.Day }),
            weights: [0.8, 1.1, 0.8, 1.6]);
        foreach (var b in items) b.Padding = new Thickness(4, 4, 4, 5);
        _kindButtons = items;
        root.Children.Add(track);

        // navigation
        var nav = new Grid();
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var prev = NavButton("\uE76B", "Período anterior", -1);
        var next = NavButton("\uE76C", "Próximo período", 1);
        Grid.SetColumn(_periodTitle, 1);
        Grid.SetColumn(next, 2);
        nav.Children.Add(prev);
        nav.Children.Add(_periodTitle);
        nav.Children.Add(next);
        root.Children.Add(nav);

        _customFrom.Date = DateTimeOffset.Now.AddDays(-6);
        _customTo.Date = DateTimeOffset.Now;
        _customFrom.DateChanged += (_, _) => ApplyCustomRange();
        _customTo.DateChanged += (_, _) => ApplyCustomRange();
        _customRange.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _customRange.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _customRange.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var ate = Theme.Text("até", "CaptionTextStyle");
        ate.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(ate, 1);
        Grid.SetColumn(_customTo, 2);
        _customRange.Children.Add(_customFrom);
        _customRange.Children.Add(ate);
        _customRange.Children.Add(_customTo);
        root.Children.Add(_customRange);

        // summary card: total + chart + legend
        var card = new StackPanel { Spacing = 8 };
        var totalRow = new Grid();
        totalRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        totalRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var totals = new StackPanel { Orientation = Orientation.Horizontal };
        totals.Children.Add(_total);
        totals.Children.Add(_subtotal);
        totalRow.Children.Add(totals);
        _importing.Children.Add(new ProgressRing { Width = 12, Height = 12, IsActive = true, MinWidth = 0, MinHeight = 0 });
        _importing.Children.Add(Theme.Text("importando histórico…", "TertiaryCaptionTextStyle"));
        Grid.SetColumn(_importing, 1);
        totalRow.Children.Add(_importing);
        card.Children.Add(totalRow);
        card.Children.Add(_chart);

        var legendRow = new Grid { ColumnSpacing = 8 };
        legendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        legendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        legendRow.Children.Add(_legend);
        Grid.SetColumn(_projectFilter, 1);
        legendRow.Children.Add(_projectFilter);
        ToolTipService.SetToolTip(_projectFilter, "Filtrar por projeto");
        _projectFilter.SelectionChanged += (_, _) =>
        {
            if (_suppressFilterEvent) return;
            var sel = _projectFilter.SelectedItem as string;
            _project = sel is null || _projectFilter.SelectedIndex == 0 ? null : sel;
            _ = ReloadAsync();
        };
        card.Children.Add(legendRow);
        root.Children.Add(Theme.Card(card, new Thickness(14, 10, 14, 12)));

        // projects
        var header = Theme.Text("Projetos", "TertiaryCaptionTextStyle");
        header.FontWeight = FontWeights.SemiBold;
        header.Margin = new Thickness(4, 2, 0, -4);
        root.Children.Add(header);
        root.Children.Add(new ScrollViewer
        {
            Content = _projectList,
            MaxHeight = double.IsNaN(Width) ? 640 : 230,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        return root;
    }

    private Button NavButton(string glyph, string tooltip, int dir)
    {
        var b = Theme.IconButton(glyph, tooltip, 11);
        b.Click += (_, _) =>
        {
            _period = _period.Shift(dir);
            if (_period.Kind == PeriodKind.Custom)
            {
                _customFrom.Date = _period.Start;
                _customTo.Date = _period.End.AddDays(-1);
            }
            _selectedColumns.Clear();
            _ = ReloadAsync();
        };
        return b;
    }

    private static int KindIndex(PeriodKind kind) => kind switch
    {
        PeriodKind.Week => 1,
        PeriodKind.Month => 2,
        PeriodKind.Custom => 3,
        _ => 0,
    };

    private void SetKind(PeriodKind kind)
    {
        Theme.Select(_kindButtons, KindIndex(kind));
        _customRange.Visibility = kind == PeriodKind.Custom ? Visibility.Visible : Visibility.Collapsed;
        var anchor = _period.Kind == PeriodKind.Day ? _period.Start : DateTime.Today;
        _period = kind == PeriodKind.Custom
            ? ReportPeriod.Custom(_customFrom.Date?.Date ?? DateTime.Today.AddDays(-6), _customTo.Date?.Date ?? DateTime.Today)
            : ReportPeriod.Of(kind, anchor);
        _selectedColumns.Clear();
        _ = ReloadAsync();
    }

    private void ApplyCustomRange()
    {
        if (_period.Kind != PeriodKind.Custom || _customFrom.Date is null || _customTo.Date is null) return;
        var p = ReportPeriod.Custom(_customFrom.Date.Value.Date, _customTo.Date.Value.Date);
        if (p == _period) return;
        _period = p;
        _ = ReloadAsync();
    }

    private void ReloadThrottled()
    {
        if (!IsLoaded || _reloadQueued) return;
        var wait = TimeSpan.FromSeconds(5) - (DateTime.UtcNow - _lastReload);
        if (wait <= TimeSpan.Zero)
        {
            _ = ReloadAsync();
            return;
        }
        _reloadQueued = true;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = wait;
        timer.IsRepeating = false;
        timer.Tick += (t, _) =>
        {
            t.Stop();
            _reloadQueued = false;
            _ = ReloadAsync();
        };
        timer.Start();
    }

    public async Task ReloadAsync()
    {
        var version = ++_reloadVersion;
        _lastReload = DateTime.UtcNow;
        _periodTitle.Text = Capitalize(_period.Title);
        var accounts = _accounts();
        IReadOnlySet<string>? filter = _hiddenAccounts.Count == 0 ? null : accounts.Select(a => a.Id).Where(id => !_hiddenAccounts.Contains(id)).ToHashSet();
        HoursReport report;
        Dictionary<string, string> colors;
        HashSet<string> custom;
        try
        {
            report = await _hours.BuildReportAsync(_period, filter, _project);
            // project colours once per reload, off the UI thread (Render runs on every click)
            (colors, custom) = await Task.Run(() =>
            {
                var map = _hours.ProjectColorMap(report.AllProjects.Concat(report.Projects.Select(p => p.Name)));
                HashSet<string> set;
                try
                {
                    set = new(_hours.Database.LoadProjectColors().Keys, StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception ex)
                {
                    Core.Log.Error("project colours failed", ex);
                    set = new(StringComparer.OrdinalIgnoreCase);
                }
                return (map, set);
            });
        }
        catch (Exception ex)
        {
            Core.Log.Error("hours report failed", ex);
            return;
        }
        if (version != _reloadVersion) return;
        _report = report;
        _projectColors = colors;
        _customColors = custom;
        // every ~5 s while Claude Code is active: rebuild only when something shown changed
        var key = RenderKey();
        if (key == _renderedKey) return;
        Render();
    }

    /// <summary>Cheap fingerprint of what <see cref="Render"/> draws.</summary>
    private string RenderKey()
    {
        var r = _report!;
        return string.Join("\u001f",
            _period.ToString(), _project ?? "",
            string.Join(",", _hiddenAccounts.Order()), string.Join(",", _selectedColumns.Order()), string.Join(",", _expandedProjects.Order()),
            string.Join(",", _accounts().Select(a => a.Id + "=" + a.Label)),
            r.TotalMs.ToString(CultureInfo.InvariantCulture),
            string.Join(",", r.Buckets.Select(b => b.TotalMs)),
            string.Join(",", r.Projects.Select(p => $"{p.Name}={p.TotalMs}/{p.Sessions.Count}/{p.Tokens.Total}")),
            string.Join(",", r.AllProjects),
            string.Join(",", _projectColors.Select(kv => kv.Key + kv.Value)), string.Join(",", _customColors.Order()));
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], PtBr) + s[1..];

    // ---------- rendering ----------

    private Dictionary<string, (string Label, SolidColorBrush Brush)> AccountStyles()
    {
        var d = new Dictionary<string, (string, SolidColorBrush)>();
        var accounts = _accounts();
        for (var i = 0; i < accounts.Count; i++) d[accounts[i].Id] = (accounts[i].Label, Theme.BrushFromHex(Palette[i % Palette.Length]));
        return d;
    }

    private Brush ProjectBrush(string project) =>
        _projectColors.TryGetValue(project, out var hex) ? Theme.BrushFromHex(hex) : Theme.TextTertiary;

    private static (string Label, Brush Brush) StyleFor(Dictionary<string, (string Label, SolidColorBrush Brush)> styles, string account) =>
        styles.TryGetValue(account, out var s) ? (s.Label, s.Brush) : ("(conta removida)", Theme.TextTertiary);

    private void Render()
    {
        if (_report is null) return;
        _renderedKey = RenderKey();
        var styles = AccountStyles();
        RenderTotal();
        RenderChart();
        RenderLegend(styles);
        RenderProjectFilter();
        RenderProjects(styles);
    }

    private void RenderTotal()
    {
        var r = _report!;
        if (_period.Kind == PeriodKind.Day && _selectedColumns.Count > 0)
        {
            var sum = _selectedColumns.Where(i => i < r.Buckets.Count).Sum(i => r.Buckets[i].TotalMs);
            _total.Text = IntervalMath.FormatDuration(sum);
            _subtotal.Text = $"seleção ({_selectedColumns.Count}h) · dia {IntervalMath.FormatDuration(r.TotalMs)}";
            return;
        }
        _total.Text = IntervalMath.FormatDuration(r.TotalMs);
        _subtotal.Text = _period.Kind == PeriodKind.Custom
            ? $"média {IntervalMath.FormatDuration(r.AveragePerDayMs)}/dia"
            : "";
    }

    /// <summary>Compact axis/scale label: "45m", "2h", "1h30".</summary>
    private static string Short(long ms)
    {
        var minutes = (long)Math.Round(ms / 60000.0);
        if (minutes < 60) return $"{minutes}m";
        var h = minutes / 60;
        var m = minutes % 60;
        return m == 0 ? $"{h}h" : $"{h}h{m:00}";
    }

    /// <summary>Rounds the chart maximum up to a friendly value so gridlines read well.</summary>
    private static long NiceMax(long ms)
    {
        long[] steps = [10, 15, 20, 30, 45, 60, 90, 120, 180, 240, 300, 360, 480, 600, 720, 900, 1200, 1440];
        var minutes = ms / 60000.0;
        foreach (var s in steps)
        {
            if (minutes <= s) return s * 60000L;
        }
        return (long)(Math.Ceiling(minutes / 120) * 120 * 60000);
    }

    private void RenderChart()
    {
        var r = _report!;
        _chart.Children.Clear();
        _chart.ColumnDefinitions.Clear();
        _chart.RowDefinitions.Clear();
        _chart.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ChartHeight) });
        _chart.RowDefinitions.Add(new RowDefinition { Height = new GridLength(AxisHeight) });
        var n = r.Buckets.Count;
        if (n == 0) return;
        var rawMax = r.Buckets.Max(b => b.TotalMs);
        var max = rawMax <= 0 ? 60 * 60000L : NiceMax(rawMax);
        // biggest project of the period at the bottom of every bar, same order in all bars
        var projectOrder = r.Projects.Select(p => p.Name).ToList();
        int Rank(string project) => projectOrder.FindIndex(p => string.Equals(p, project, StringComparison.OrdinalIgnoreCase)) is var ix && ix >= 0 ? ix : int.MaxValue;

        for (var i = 0; i < n; i++) _chart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _chart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ScaleColumnWidth) });

        // gridlines (top, middle, baseline) + scale labels
        foreach (var (frac, label) in new[] { (1.0, Short(max)), (0.5, Short(max / 2)), (0.0, (string?)null) })
        {
            var line = new Rectangle
            {
                Height = 1,
                Fill = frac == 0 ? Theme.Divider : Theme.GridLine,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, Math.Round(ChartHeight * (1 - frac)) - (frac == 0 ? 1 : 0), 0, 0),
                IsHitTestVisible = false,
            };
            Grid.SetColumnSpan(line, n);
            _chart.Children.Add(line);
            if (label is null) continue;
            var t = new TextBlock
            {
                Text = label,
                FontSize = 10,
                Foreground = Theme.TextTertiary,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, Math.Round(ChartHeight * (1 - frac)) - 7, 0, 0),
            };
            Grid.SetColumn(t, n);
            _chart.Children.Add(t);
        }

        var gap = n > 20 ? 1.0 : n > 10 ? 2.5 : 5;
        var radius = n > 20 ? 1.5 : 3;
        for (var i = 0; i < n; i++)
        {
            var bucket = r.Buckets[i];
            var index = i;
            var selected = _selectedColumns.Contains(i);
            var column = new Grid
            {
                Background = selected ? Theme.SubtleHover : Theme.Transparent,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(gap / 2, 0, gap / 2, 1),
            };
            // sender, not the captured column (see HoverRow)
            column.PointerEntered += (s, _) => { if (!_selectedColumns.Contains(index)) ((Grid)s).Background = Theme.SubtlePressed; };
            column.PointerExited += (s, _) => { if (!_selectedColumns.Contains(index)) ((Grid)s).Background = Theme.Transparent; };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Spacing = 1 };
            if (bucket.TotalMs > 0)
            {
                // one segment per project, in the project's colour (bottom-up: biggest project first)
                var parts = bucket.PerProject.Where(kv => kv.Value > 0)
                    .OrderBy(kv => Rank(kv.Key)).ThenByDescending(kv => kv.Value).ToList();
                if (parts.Count == 0) parts = [new KeyValuePair<string, long>("", bucket.TotalMs)];
                parts.Reverse();
                for (var p = 0; p < parts.Count; p++)
                {
                    var (project, ms) = parts[p];
                    var top = p == 0;
                    stack.Children.Add(new Border
                    {
                        Height = Math.Max(2, (ChartHeight - 2) * ms / max - (parts.Count > 1 ? 1 : 0)),
                        Background = ProjectBrush(project),
                        CornerRadius = top ? new CornerRadius(radius, radius, 0.5, 0.5) : new CornerRadius(0.5),
                    });
                }
            }
            column.Children.Add(stack);
            ToolTipService.SetToolTip(column, LazyTip(bucket));
            column.Tapped += (_, e) =>
            {
                e.Handled = true;
                OnColumnTapped(index);
            };
            Grid.SetColumn(column, i);
            _chart.Children.Add(column);

            var label = AxisLabel(i, n, bucket);
            if (label is not null)
            {
                var t = new TextBlock
                {
                    Text = label,
                    FontSize = 10,
                    Foreground = Theme.TextTertiary,
                    HorizontalAlignment = _period.Kind == PeriodKind.Week ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                    Margin = new Thickness(_period.Kind == PeriodKind.Week ? 0 : 1, 3, 0, 0),
                    IsHitTestVisible = false,
                };
                Grid.SetColumn(t, i);
                Grid.SetRow(t, 1);
                if (_period.Kind != PeriodKind.Week) Grid.SetColumnSpan(t, Math.Min(4, n - i));
                _chart.Children.Add(t);
            }
        }
    }

    private string? AxisLabel(int i, int n, HoursBucket b) => _period.Kind switch
    {
        PeriodKind.Day => i % 6 == 0 ? $"{b.Start:HH}h" : null,
        PeriodKind.Week => b.Start.ToString("ddd", PtBr).TrimEnd('.'),
        _ => n <= 14 || i % 5 == 0 ? b.Start.ToString("dd", PtBr) : null,
    };

    private UIElement BucketTooltip(HoursBucket b, Dictionary<string, (string Label, SolidColorBrush Brush)> styles)
    {
        var title = _period.HourlyBuckets
            ? $"{b.Start:HH:mm}–{b.End:HH:mm}"
            : Capitalize(b.Start.ToString("ddd, dd/MM", PtBr));
        var panel = new StackPanel { Spacing = 3, MinWidth = 150 };
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Theme.Text(title, "BodyStrongTextStyle"));
        var total = Theme.Text(IntervalMath.FormatDuration(b.TotalMs), "BodyStrongTextStyle");
        Grid.SetColumn(total, 1);
        head.Children.Add(total);
        panel.Children.Add(head);
        // projects first (they are what the bar colours mean)
        var projects = b.PerProject.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ToList();
        foreach (var (name, ms) in projects.Take(6)) panel.Children.Add(KeyValueRow(name, IntervalMath.FormatDuration(ms), ProjectBrush(name)));
        if (projects.Count > 6)
        {
            var rest = projects.Skip(6).Sum(kv => kv.Value);
            panel.Children.Add(KeyValueRow($"+{projects.Count - 6} outros", IntervalMath.FormatDuration(rest), null));
        }
        if (b.PerAccount.Count(kv => kv.Value > 0) > 1 || _accounts().Count > 1)
        {
            var h = Theme.Text("Contas", "TertiaryCaptionTextStyle");
            h.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(h);
            foreach (var (acc, ms) in b.PerAccount.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value))
            {
                panel.Children.Add(KeyValueRow(StyleFor(styles, acc).Label, IntervalMath.FormatDuration(ms), null));
            }
        }
        if (!_period.HourlyBuckets && b.TotalMs > 0)
        {
            var hint = Theme.Text("clique para ver o dia", "TertiaryCaptionTextStyle");
            hint.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(hint);
        }
        else if (_period.HourlyBuckets)
        {
            var hint = Theme.Text("clique para somar à seleção", "TertiaryCaptionTextStyle");
            hint.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(hint);
        }
        return panel;
    }

    private static Grid KeyValueRow(string key, string value, Brush? dot)
    {
        var g = new Grid { ColumnSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (dot is not null) g.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = dot, VerticalAlignment = VerticalAlignment.Center });
        var k = Theme.Text(key, "CaptionTextStyle");
        k.TextTrimming = TextTrimming.CharacterEllipsis;
        k.MaxWidth = 200;
        Grid.SetColumn(k, 1);
        g.Children.Add(k);
        var v = Theme.Text(value, "CaptionTextStyle");
        v.Foreground = Theme.TextPrimary;
        Grid.SetColumn(v, 2);
        g.Children.Add(v);
        return g;
    }

    private void OnColumnTapped(int index)
    {
        if (_report is null) return;
        if (_period.Kind == PeriodKind.Day)
        {
            if (!_selectedColumns.Add(index)) _selectedColumns.Remove(index);
            Render();
            return;
        }
        var day = _report.Buckets[index].Start;
        Theme.Select(_kindButtons, 0);
        _customRange.Visibility = Visibility.Collapsed;
        _period = ReportPeriod.DayOf(day);
        _selectedColumns.Clear();
        _ = ReloadAsync();
    }

    private void RenderLegend(Dictionary<string, (string Label, SolidColorBrush Brush)> styles)
    {
        _legend.Children.Clear();
        var accounts = _accounts();
        if (accounts.Count < 2 && _hiddenAccounts.Count == 0) return;
        foreach (var a in accounts)
        {
            var (label, _) = StyleFor(styles, a.Id);
            var hidden = _hiddenAccounts.Contains(a.Id);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            // the bars are coloured by project, so the account filter shows a check instead of a colour dot
            var check = Theme.Icon(hidden ? "" : "", 9, Theme.TextSecondary);
            check.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(check);
            var text = Theme.Text(label, "CaptionTextStyle");
            text.Foreground = Theme.TextPrimary;
            text.MaxWidth = 90;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            content.Children.Add(text);
            var chip = new Button
            {
                Style = Theme.Style("SubtleButtonStyle"),
                Content = content,
                Padding = new Thickness(8, 3, 9, 4),
                CornerRadius = new CornerRadius(11),
                Background = hidden ? Theme.Transparent : Theme.CardFill,
                Opacity = hidden ? 0.45 : 1,
            };
            ToolTipService.SetToolTip(chip, hidden ? "Mostrar esta conta" : "Ocultar esta conta");
            var id = a.Id;
            chip.Click += (_, _) =>
            {
                if (!_hiddenAccounts.Add(id)) _hiddenAccounts.Remove(id);
                _ = ReloadAsync();
            };
            _legend.Children.Add(chip);
        }
    }

    private void RenderProjectFilter()
    {
        _suppressFilterEvent = true;
        try
        {
            var items = new List<string> { "Todos os projetos" };
            items.AddRange(_report!.AllProjects);
            if (_project is not null && !items.Contains(_project, StringComparer.OrdinalIgnoreCase)) items.Add(_project);
            _projectFilter.ItemsSource = items;
            _projectFilter.SelectedIndex = _project is null ? 0 : items.FindIndex(p => string.Equals(p, _project, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _suppressFilterEvent = false;
        }
    }

    private void RenderProjects(Dictionary<string, (string Label, SolidColorBrush Brush)> styles)
    {
        _projectList.Children.Clear();
        var r = _report!;
        if (r.Projects.Count == 0)
        {
            var empty = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10) };
            empty.Children.Add(Theme.Icon("\uE823", 18, Theme.TextTertiary));
            empty.Children.Add(Theme.Text("Nenhuma atividade neste período.", "TertiaryCaptionTextStyle"));
            _projectList.Children.Add(empty);
            return;
        }
        var max = Math.Max(1, r.Projects.Max(p => p.TotalMs));
        foreach (var p in r.Projects)
        {
            var expanded = _expandedProjects.Contains(p.Name);
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PillWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });

            // real button (keyboard / UI Automation); tapping anywhere on the row does the same
            var chevron = new Button
            {
                Style = Theme.Style("SubtleButtonStyle"),
                Content = Theme.Icon(expanded ? "\uE70D" : "\uE76C", 8, Theme.TextTertiary),
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                Margin = new Thickness(-4, 0, 0, 0),
                CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(chevron, (expanded ? "Recolher " : "Expandir ") + p.Name);
            var toggleName = p.Name;
            chevron.Click += (_, _) =>
            {
                if (!_expandedProjects.Add(toggleName)) _expandedProjects.Remove(toggleName);
                Render();
            };
            row.Children.Add(chevron);
            var projectBrush = ProjectBrush(p.Name);
            var dot = new Ellipse { Width = 8, Height = 8, Fill = projectBrush, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(dot, 1);
            row.Children.Add(dot);
            var name = Theme.Text(p.Name);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 2);
            row.Children.Add(name);

            var pill = Pill([(projectBrush, PillWidth * p.TotalMs / max)]);
            Grid.SetColumn(pill, 3);
            row.Children.Add(pill);

            var total = Theme.Text(IntervalMath.FormatDuration(p.TotalMs), "CaptionTextStyle");
            total.FontSize = 12;
            total.TextAlignment = TextAlignment.Right;
            total.HorizontalAlignment = HorizontalAlignment.Right;
            total.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(total, 4);
            row.Children.Add(total);

            var rowHost = HoverRow(row, new Thickness(6, 6, 6, 6));
            if (expanded) rowHost.Background = Theme.CardFill;
            ToolTipService.SetToolTip(rowHost, LazyTip(p));
            var projectName = p.Name;
            rowHost.Tapped += (_, e) =>
            {
                e.Handled = true;
                if (!_expandedProjects.Add(projectName)) _expandedProjects.Remove(projectName);
                Render();
            };
            _projectList.Children.Add(rowHost);

            if (!expanded) continue;
            var sessions = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var s in p.Sessions)
            {
                var srow = new Grid { ColumnSpacing = 8 };
                srow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                srow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                srow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                srow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
                srow.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = StyleFor(styles, s.Account).Brush, VerticalAlignment = VerticalAlignment.Center });
                var title = Theme.Text(string.IsNullOrWhiteSpace(s.Title) ? "(sem título)" : s.Title!, "CaptionTextStyle");
                title.Foreground = Theme.TextPrimary;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTipService.SetToolTip(title, $"{s.Title}\n{s.Cwd}\nsessão {s.SessionId}");
                Grid.SetColumn(title, 1);
                srow.Children.Add(title);
                var start = Theme.Text(DateTimeOffset.FromUnixTimeMilliseconds(s.StartMs).ToLocalTime().ToString("HH:mm · dd/MM", PtBr), "TertiaryCaptionTextStyle");
                Grid.SetColumn(start, 2);
                srow.Children.Add(start);
                var dur = Theme.Text(IntervalMath.FormatDuration(s.DurationMs), "CaptionTextStyle");
                dur.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(dur, 3);
                srow.Children.Add(dur);
                sessions.Children.Add(new Border { Child = srow, Padding = new Thickness(24, 4, 6, 4) });
            }
            sessions.Children.Add(ColorEditor(p.Name));
            _projectList.Children.Add(sessions);
        }
    }

    private static readonly (string Hex, string Name)[] ProjectSwatches =
        ProjectColors.Palette.Select((hex, i) => (hex, $"Cor {i + 1}")).ToArray();

    /// <summary>"Cor do projeto": palette swatches, custom picker and "restaurar padrão".</summary>
    private UIElement ColorEditor(string project)
    {
        var box = new StackPanel { Spacing = 6, Margin = new Thickness(24, 6, 6, 4) };
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Theme.Text("Cor do projeto", "TertiaryCaptionTextStyle");
        label.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(label);
        if (_customColors.Contains(project))
        {
            var reset = new Button { Style = Theme.Style("SubtleButtonStyle"), Content = "restaurar padrão", FontSize = 11, Padding = new Thickness(6, 2, 6, 3) };
            reset.Click += (_, _) =>
            {
                _hours.SetProjectColor(project, null);
                // the colours are read with the report
                _ = ReloadAsync();
            };
            Grid.SetColumn(reset, 1);
            head.Children.Add(reset);
        }
        box.Children.Add(head);
        var choice = new Controls.ColorChoice(ProjectSwatches, () => _projectColors.TryGetValue(project, out var c) ? c : "", hex =>
        {
            _hours.SetProjectColor(project, hex);
            DispatcherQueue.TryEnqueue(() => _ = ReloadAsync());
        }, live: false, swatchSize: 14);
        box.Children.Add(choice);
        return box;
    }

    /// <summary>Rounded pill bar made of coloured segments over a faint track.</summary>
    private static Grid Pill(List<(Brush Brush, double Width)> segments)
    {
        var host = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
        host.Children.Add(new Border { Background = Theme.Track, CornerRadius = new CornerRadius(3) });
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1 };
        for (var i = 0; i < segments.Count; i++)
        {
            var (brush, width) = segments[i];
            var left = i == 0 ? 3 : 0;
            var right = i == segments.Count - 1 ? 3 : 0;
            stack.Children.Add(new Border
            {
                Width = Math.Max(3, width - (segments.Count > 1 ? 1 : 0)),
                Background = brush,
                CornerRadius = new CornerRadius(left, right, right, left),
            });
        }
        host.Children.Add(stack);
        return host;
    }

    /// <summary>Wraps a row in a rounded border with a hover fill.</summary>
    internal static Border HoverRow(UIElement child, Thickness padding)
    {
        var b = new Border { Child = child, Padding = padding, CornerRadius = new CornerRadius(6), Background = Theme.Transparent };
        b.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(83) };
        // Use the sender, never capture the element in its own handlers: in WinUI that cycle kept every discarded
        // row (and its whole subtree) alive, so lists rebuilt often grew memory without limit.
        Brush? resting = null;
        b.PointerEntered += (s, _) =>
        {
            var self = (Border)s;
            resting = self.Background;
            self.Background = Theme.SubtleHover;
        };
        b.PointerExited += (s, _) => ((Border)s).Background = resting ?? Theme.Transparent;
        return b;
    }

    /// <summary>
    /// Tooltip whose content is built when it opens: a period has dozens of bars and projects and most tooltips are
    /// never seen. The data sits in Tag and the handler uses the sender, so nothing captures the element.
    /// </summary>
    private ToolTip LazyTip(object data)
    {
        var tip = new ToolTip { Content = "…", Tag = data };
        tip.Opened += OnLazyTipOpened;
        return tip;
    }

    private void OnLazyTipOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ToolTip { Content: string } tip) return;
        tip.Content = tip.Tag switch
        {
            HoursBucket b => BucketTooltip(b, AccountStyles()),
            ProjectSummary p => ProjectTooltip(p, AccountStyles()),
            _ => tip.Content,
        };
    }

    private static UIElement ProjectTooltip(ProjectSummary p, Dictionary<string, (string Label, SolidColorBrush Brush)> styles)
    {
        var panel = new StackPanel { Spacing = 3, MinWidth = 170 };
        panel.Children.Add(Theme.Text(p.Name, "BodyStrongTextStyle"));
        panel.Children.Add(Theme.Text($"{IntervalMath.FormatDuration(p.TotalMs)} · {p.Sessions.Count} {(p.Sessions.Count == 1 ? "sessão" : "sessões")}", "CaptionTextStyle"));
        foreach (var (acc, ms) in p.PerAccount.OrderByDescending(kv => kv.Value))
        {
            var (label, brush) = StyleFor(styles, acc);
            panel.Children.Add(KeyValueRow(label, IntervalMath.FormatDuration(ms), brush));
        }
        if (p.Tokens.Total > 0)
        {
            var h = Theme.Text("Tokens", "TertiaryCaptionTextStyle");
            h.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(h);
            panel.Children.Add(KeyValueRow("entrada", Compact(p.Tokens.Input), null));
            panel.Children.Add(KeyValueRow("saída", Compact(p.Tokens.Output), null));
            panel.Children.Add(KeyValueRow("cache lido", Compact(p.Tokens.CacheRead), null));
            panel.Children.Add(KeyValueRow("cache criado", Compact(p.Tokens.CacheCreation), null));
        }
        return panel;
    }

    private static string Compact(long n) => n switch
    {
        >= 1_000_000_000 => (n / 1e9).ToString("0.#", PtBr) + "B",
        >= 1_000_000 => (n / 1e6).ToString("0.#", PtBr) + "M",
        >= 1_000 => (n / 1e3).ToString("0.#", PtBr) + "k",
        _ => n.ToString(PtBr),
    };
}
