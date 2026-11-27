using System.Globalization;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Hours;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Horas" tab: period selector, total, stacked bar chart per account and project list.</summary>
public sealed partial class HoursView : UserControl
{
    public const double ViewWidth = 380;
    private const double ChartHeight = 70;

    public static readonly string[] Palette = ["#6aa7ff", "#c18cff", "#ffa65c", "#4dd0c4", "#ff7ab6", "#e3c43b"];

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly SolidColorBrush Grey = new(Color.FromArgb(255, 154, 154, 163));
    private static readonly SolidColorBrush Light = new(Color.FromArgb(255, 230, 230, 234));
    private static readonly SolidColorBrush Track = new(Color.FromArgb(28, 255, 255, 255));
    private static readonly SolidColorBrush SelectedBg = new(Color.FromArgb(40, 255, 255, 255));

    private readonly HoursService _hours;
    private readonly Func<IReadOnlyList<AccountConfig>> _accounts;
    private readonly Dictionary<PeriodKind, ToggleButton> _kindButtons = [];
    private readonly TextBlock _periodTitle = new() { FontSize = 12, Foreground = Light, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _total = new() { FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Light };
    private readonly TextBlock _subtotal = new() { FontSize = 11, Foreground = Grey, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 5) };
    private readonly TextBlock _importing = new() { Text = "importando histórico…", FontSize = 10, Foreground = Grey, Visibility = Visibility.Collapsed };
    private readonly Grid _chart = new() { Height = ChartHeight + 14 };
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 10 };
    private readonly ComboBox _projectFilter = new() { FontSize = 11, MinWidth = 150, MinHeight = 0, Padding = new Thickness(8, 2, 8, 2) };
    private readonly StackPanel _projectList = new() { Spacing = 2 };
    private readonly StackPanel _customRange = new() { Orientation = Orientation.Horizontal, Spacing = 6, Visibility = Visibility.Collapsed };
    private readonly CalendarDatePicker _customFrom = new() { FontSize = 11, DateFormat = "{day.integer}/{month.integer}/{year.full}" };
    private readonly CalendarDatePicker _customTo = new() { FontSize = 11, DateFormat = "{day.integer}/{month.integer}/{year.full}" };
    private readonly HashSet<string> _hiddenAccounts = [];
    private readonly HashSet<int> _selectedColumns = [];
    private readonly HashSet<string> _expandedProjects = new(StringComparer.OrdinalIgnoreCase);

    private ReportPeriod _period = ReportPeriod.DayOf(DateTime.Today);
    private string? _project;
    private HoursReport? _report;
    private bool _suppressFilterEvent;
    private int _reloadVersion;
    private DateTime _lastReload = DateTime.MinValue;
    private bool _reloadQueued;

    public HoursView(HoursService hours, Func<IReadOnlyList<AccountConfig>> accounts)
    {
        _hours = hours;
        _accounts = accounts;
        Width = ViewWidth;
        Content = BuildLayout();
        _hours.ImportingChanged += importing => DispatcherQueue.TryEnqueue(() =>
            _importing.Visibility = importing ? Visibility.Visible : Visibility.Collapsed);
        _hours.DataChanged += () => DispatcherQueue.TryEnqueue(ReloadThrottled);
        _importing.Visibility = _hours.IsImporting ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => _ = ReloadAsync();
    }

    private UIElement BuildLayout()
    {
        var root = new StackPanel { Spacing = 6 };

        // period kind
        var kinds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (kind, text) in new[] { (PeriodKind.Day, "Dia"), (PeriodKind.Week, "Semana"), (PeriodKind.Month, "Mês"), (PeriodKind.Custom, "Personalizado") })
        {
            var b = new ToggleButton { Content = text, FontSize = 11, Padding = new Thickness(8, 2, 8, 2), MinHeight = 0, IsChecked = kind == PeriodKind.Day };
            b.Click += (_, _) => SetKind(kind);
            _kindButtons[kind] = b;
            kinds.Children.Add(b);
        }
        root.Children.Add(kinds);

        // navigation
        var nav = new Grid();
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var prev = NavButton("‹", -1);
        var next = NavButton("›", 1);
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
        _customRange.Children.Add(_customFrom);
        _customRange.Children.Add(new TextBlock { Text = "até", Foreground = Grey, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        _customRange.Children.Add(_customTo);
        root.Children.Add(_customRange);

        // total
        var totalRow = new StackPanel { Orientation = Orientation.Horizontal };
        totalRow.Children.Add(_total);
        totalRow.Children.Add(_subtotal);
        root.Children.Add(totalRow);
        root.Children.Add(_importing);

        // chart + legend
        root.Children.Add(_chart);
        var legendRow = new Grid();
        legendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        legendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        legendRow.Children.Add(_legend);
        Grid.SetColumn(_projectFilter, 1);
        legendRow.Children.Add(_projectFilter);
        _projectFilter.SelectionChanged += (_, _) =>
        {
            if (_suppressFilterEvent) return;
            var sel = _projectFilter.SelectedItem as string;
            _project = sel is null || _projectFilter.SelectedIndex == 0 ? null : sel;
            _ = ReloadAsync();
        };
        root.Children.Add(legendRow);

        // projects
        root.Children.Add(new ScrollViewer
        {
            Content = _projectList,
            MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        return root;
    }

    private Button NavButton(string text, int dir)
    {
        var b = new Button { Content = text, FontSize = 14, Padding = new Thickness(10, 0, 10, 2), MinHeight = 0, Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0) };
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

    private void SetKind(PeriodKind kind)
    {
        foreach (var (k, b) in _kindButtons) b.IsChecked = k == kind;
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
        _periodTitle.Text = _period.Title;
        var accounts = _accounts();
        IReadOnlySet<string>? filter = _hiddenAccounts.Count == 0 ? null : accounts.Select(a => a.Id).Where(id => !_hiddenAccounts.Contains(id)).ToHashSet();
        HoursReport report;
        try
        {
            report = await _hours.BuildReportAsync(_period, filter, _project);
        }
        catch (Exception ex)
        {
            Core.Log.Error("hours report failed", ex);
            return;
        }
        if (version != _reloadVersion) return;
        _report = report;
        Render();
    }

    // ---------- rendering ----------

    private Dictionary<string, (string Label, SolidColorBrush Brush)> AccountStyles()
    {
        var d = new Dictionary<string, (string, SolidColorBrush)>();
        var accounts = _accounts();
        for (var i = 0; i < accounts.Count; i++) d[accounts[i].Id] = (accounts[i].Label, BrushFromHex(Palette[i % Palette.Length]));
        return d;
    }

    private (string Label, SolidColorBrush Brush) StyleFor(Dictionary<string, (string Label, SolidColorBrush Brush)> styles, string account) =>
        styles.TryGetValue(account, out var s) ? s : ("(conta removida)", Grey);

    private void Render()
    {
        if (_report is null) return;
        var styles = AccountStyles();
        RenderTotal();
        RenderChart(styles);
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

    private void RenderChart(Dictionary<string, (string Label, SolidColorBrush Brush)> styles)
    {
        var r = _report!;
        _chart.Children.Clear();
        _chart.ColumnDefinitions.Clear();
        _chart.RowDefinitions.Clear();
        _chart.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ChartHeight) });
        _chart.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        var n = r.Buckets.Count;
        if (n == 0) return;
        var max = Math.Max(r.Buckets.Max(b => b.TotalMs), 1);
        var accountOrder = _accounts().Select(a => a.Id).ToList();

        for (var i = 0; i < n; i++)
        {
            _chart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var bucket = r.Buckets[i];
            var index = i;
            var column = new Grid
            {
                Background = _selectedColumns.Contains(i) ? SelectedBg : new SolidColorBrush(Colors.Transparent),
                Margin = new Thickness(n > 20 ? 0.5 : 1.5, 0, n > 20 ? 0.5 : 1.5, 0),
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            if (bucket.TotalMs == 0)
            {
                stack.Children.Add(new Rectangle { Height = 1, Fill = Track });
            }
            else
            {
                // bottom-up: first account at the bottom
                var parts = bucket.PerAccount.OrderBy(kv => accountOrder.IndexOf(kv.Key) is var ix && ix < 0 ? int.MaxValue : ix).ToList();
                parts.Reverse();
                foreach (var (acc, ms) in parts)
                {
                    stack.Children.Add(new Rectangle
                    {
                        Height = Math.Max(1, ChartHeight * ms / max),
                        Fill = StyleFor(styles, acc).Brush,
                        RadiusX = 1.5,
                        RadiusY = 1.5,
                    });
                }
            }
            column.Children.Add(stack);
            ToolTipService.SetToolTip(column, BucketTooltip(bucket, styles));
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
                var t = new TextBlock { Text = label, FontSize = 9, Foreground = Grey, HorizontalAlignment = HorizontalAlignment.Left };
                Grid.SetColumn(t, i);
                Grid.SetRow(t, 1);
                Grid.SetColumnSpan(t, Math.Min(4, n - i));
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

    private string BucketTooltip(HoursBucket b, Dictionary<string, (string Label, SolidColorBrush Brush)> styles)
    {
        var title = _period.HourlyBuckets
            ? $"{b.Start:HH:mm}–{b.End:HH:mm}"
            : b.Start.ToString("ddd, dd/MM", PtBr);
        var lines = new List<string> { $"{title} · {IntervalMath.FormatDuration(b.TotalMs)}" };
        foreach (var (acc, ms) in b.PerAccount.OrderByDescending(kv => kv.Value))
        {
            lines.Add($"  {StyleFor(styles, acc).Label}: {IntervalMath.FormatDuration(ms)}");
        }
        var top = b.PerProject.OrderByDescending(kv => kv.Value).Take(4).ToList();
        if (top.Count > 0)
        {
            lines.Add("Projetos:");
            lines.AddRange(top.Select(kv => $"  {kv.Key}: {IntervalMath.FormatDuration(kv.Value)}"));
        }
        if (!_period.HourlyBuckets) lines.Add("(clique para ver o dia)");
        return string.Join("\n", lines);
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
        foreach (var (k, b) in _kindButtons) b.IsChecked = k == PeriodKind.Day;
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
            var (label, brush) = StyleFor(styles, a.Id);
            var hidden = _hiddenAccounts.Contains(a.Id);
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Opacity = hidden ? 0.35 : 1, Background = new SolidColorBrush(Colors.Transparent) };
            item.Children.Add(new Rectangle { Width = 8, Height = 8, RadiusX = 2, RadiusY = 2, Fill = brush, VerticalAlignment = VerticalAlignment.Center });
            item.Children.Add(new TextBlock { Text = label, FontSize = 10, Foreground = Light });
            ToolTipService.SetToolTip(item, hidden ? "Mostrar esta conta" : "Filtrar: ocultar esta conta");
            var id = a.Id;
            item.Tapped += (_, e) =>
            {
                e.Handled = true;
                if (!_hiddenAccounts.Add(id)) _hiddenAccounts.Remove(id);
                _ = ReloadAsync();
            };
            _legend.Children.Add(item);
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
            _projectList.Children.Add(new TextBlock { Text = "Nenhuma atividade neste período.", FontSize = 11, Foreground = Grey, Margin = new Thickness(0, 4, 0, 4) });
            return;
        }
        var max = Math.Max(1, r.Projects.Max(p => p.TotalMs));
        foreach (var p in r.Projects)
        {
            var expanded = _expandedProjects.Contains(p.Name);
            var row = new Grid { ColumnSpacing = 6, Background = new SolidColorBrush(Colors.Transparent), Padding = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock { Text = expanded ? "▾" : "▸", FontSize = 10, Foreground = Grey, VerticalAlignment = VerticalAlignment.Center });
            var name = new TextBlock { Text = p.Name, FontSize = 11, Foreground = Light, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Height = 6 };
            foreach (var (acc, ms) in p.PerAccount.OrderByDescending(kv => kv.Value))
            {
                bar.Children.Add(new Rectangle { Width = Math.Max(1, 70.0 * ms / max), Height = 6, Fill = StyleFor(styles, acc).Brush });
            }
            Grid.SetColumn(bar, 2);
            row.Children.Add(bar);

            var total = new TextBlock { Text = IntervalMath.FormatDuration(p.TotalMs), FontSize = 11, Foreground = Light, VerticalAlignment = VerticalAlignment.Center, MinWidth = 62, TextAlignment = TextAlignment.Right };
            Grid.SetColumn(total, 3);
            row.Children.Add(total);

            ToolTipService.SetToolTip(row, ProjectTooltip(p, styles));
            var projectName = p.Name;
            row.Tapped += (_, e) =>
            {
                e.Handled = true;
                if (!_expandedProjects.Add(projectName)) _expandedProjects.Remove(projectName);
                Render();
            };
            _projectList.Children.Add(row);

            if (!expanded) continue;
            foreach (var s in p.Sessions)
            {
                var srow = new Grid { ColumnSpacing = 6, Margin = new Thickness(18, 0, 0, 0) };
                srow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                srow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                srow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                srow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                srow.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = StyleFor(styles, s.Account).Brush, VerticalAlignment = VerticalAlignment.Center });
                var title = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(s.Title) ? "(sem título)" : s.Title,
                    FontSize = 10,
                    Foreground = Light,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                ToolTipService.SetToolTip(title, $"{s.Title}\n{s.Cwd}\nsessão {s.SessionId}");
                Grid.SetColumn(title, 1);
                srow.Children.Add(title);
                var start = new TextBlock
                {
                    Text = DateTimeOffset.FromUnixTimeMilliseconds(s.StartMs).ToLocalTime().ToString("HH:mm dd/MM", PtBr),
                    FontSize = 10,
                    Foreground = Grey,
                };
                Grid.SetColumn(start, 2);
                srow.Children.Add(start);
                var dur = new TextBlock { Text = IntervalMath.FormatDuration(s.DurationMs), FontSize = 10, Foreground = Grey, MinWidth = 56, TextAlignment = TextAlignment.Right };
                Grid.SetColumn(dur, 3);
                srow.Children.Add(dur);
                _projectList.Children.Add(srow);
            }
        }
    }

    private static string ProjectTooltip(ProjectSummary p, Dictionary<string, (string Label, SolidColorBrush Brush)> styles)
    {
        var lines = new List<string> { $"{p.Name} · {IntervalMath.FormatDuration(p.TotalMs)} · {p.Sessions.Count} sessão(ões)" };
        foreach (var (acc, ms) in p.PerAccount.OrderByDescending(kv => kv.Value))
        {
            var label = styles.TryGetValue(acc, out var s) ? s.Label : "(conta removida)";
            lines.Add($"  {label}: {IntervalMath.FormatDuration(ms)}");
        }
        if (p.Tokens.Total > 0)
        {
            lines.Add($"Tokens: entrada {Compact(p.Tokens.Input)} · saída {Compact(p.Tokens.Output)}");
            lines.Add($"  cache lido {Compact(p.Tokens.CacheRead)} · cache criado {Compact(p.Tokens.CacheCreation)}");
        }
        return string.Join("\n", lines);
    }

    private static string Compact(long n) => n switch
    {
        >= 1_000_000_000 => (n / 1e9).ToString("0.#", PtBr) + "B",
        >= 1_000_000 => (n / 1e6).ToString("0.#", PtBr) + "M",
        >= 1_000 => (n / 1e3).ToString("0.#", PtBr) + "k",
        _ => n.ToString(PtBr),
    };

    private static SolidColorBrush BrushFromHex(string hex)
    {
        var h = hex.TrimStart('#');
        return new SolidColorBrush(Color.FromArgb(255,
            Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16)));
    }
}
