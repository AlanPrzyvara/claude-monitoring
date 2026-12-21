using System.Globalization;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Hours;
using ClaudeMonitoring.Core.Notes;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using Windows.System;

namespace ClaudeMonitoring.App.Views;

/// <summary>
/// "Planilha": every note entry of today / a month as an editable table (date, note, duration, type), with totals
/// and XLSX/PDF export.
/// </summary>
public sealed partial class SpreadsheetPage : UserControl
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly GridLength[] Columns =
    [
        new(22), new(104), new(120), new(1, GridUnitType.Star), new(78), new(160), new(32), new(36),
    ];
    // index 1 = every extra type; from 2 on, (ExtraType)(index - 2)
    private static readonly string[] TypeOptions = ["Todos os tipos", "Extras (todos os tipos)", "Normal", "Extra", "Extra noturno", "Extra FDS", "Extra noturno FDS"];
    private const string AllProjects = "Todos os projetos";

    private readonly NotesStore _store;
    private readonly Func<IntPtr> _ownerHwnd;
    // Virtualised: only the rows on screen exist. Building every row of a month (3 text boxes each) on each reload
    // cost ~40 MB and seconds of CPU per reload with ~180 notes, and WinUI did not give that memory back.
    private readonly ItemsRepeater _rows = new() { Layout = new StackLayout { Spacing = 1 } };
    private readonly StackPanel _empty = new() { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 40) };
    private readonly TextBlock _emptyText = Theme.Text("", "CaptionTextStyle");
    private readonly Dictionary<NoteLine, int> _index = new(ReferenceEqualityComparer.Instance);
    private string? _shownKey;
    private readonly TextBlock _period = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 150, TextAlignment = TextAlignment.Center };
    private readonly StackPanel _monthNav = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly StackPanel _totals = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly List<ToggleButton> _mode;
    private readonly Button _sync = new() { Padding = new Thickness(0), CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Center };
    private bool _monthMode = true;
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _day = DateTime.Today;
    /// <summary>Every row of the period (unfiltered).</summary>
    private List<NoteLine> _all = [];
    /// <summary>Rows that pass the filter.</summary>
    private List<NoteLine> _shown = [];
    /// <summary>What the repeater shows: <see cref="_shown"/>, with a <see cref="NoteDayHeader"/> per day in "Mês".</summary>
    private List<object> _items = [];

    // ---- search / filters ----
    private readonly AutoSuggestBox _search = new()
    {
        PlaceholderText = "Buscar anotação ou projeto…",
        QueryIcon = new SymbolIcon(Symbol.Find),
        MinWidth = 220,
        MaxWidth = 380,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly ComboBox _typeFilter = FilterBox(196);
    private readonly ComboBox _projectFilter = FilterBox(184);
    private readonly Button _clearFilters = Theme.IconButton("", "Limpar filtros", 11);
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _searchTimer;
    private NoteFilter _filter = NoteFilter.None;
    private List<string> _projectNames = [];
    private bool _settingFilters;

    // ---- "Apenas extras do mês": selection mode (boxes pre-ticked up to the monthly limit) ----
    private bool _selecting;
    private DateTime _selectionMonth;
    private HashSet<long> _selected = [];
    /// <summary>Ids in the last extras export of the month shown (extras not in it are yellow); empty = never exported.</summary>
    private HashSet<long> _exported = [];
    private readonly Border _selectionBar;
    private readonly TextBlock _selectionText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Button> _needSelection = [];

    // ---- undo of the last send / return / delete: copies of the rows as they were ----
    private readonly Button _undo = new() { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private List<NoteLine>? _undoCopies;

    /// <summary>Text box of the cell being edited (saved before a rebuild / Ctrl+N); null when no cell is in edit mode.</summary>
    private TextBox? _editing;

    // ---- Claude Code time of the day shown in "Dia" ----
    private readonly TextBlock _hoursLine = new() { HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Collapsed };
    private long? _claudeMs;
    private DateTime _claudeDay;
    private int _hoursRequest;

    public SpreadsheetPage(NotesStore store, Func<IntPtr> ownerHwnd)
    {
        _store = store;
        _ownerHwnd = ownerHwnd;
        _period.Style = Theme.Style("BodyStrongTextStyle");
        _status.Style = Theme.Style("CaptionTextStyle");
        _hoursLine.Style = Theme.Style("CaptionTextStyle");
        _hoursLine.Foreground = Theme.TextSecondary;

        var root = new Grid { RowSpacing = 12 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ---- toolbar ----
        var bar = new Grid { ColumnSpacing = 12 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var (track, items) = Theme.Segmented(["Dia", "Mês"], 1, i =>
        {
            _monthMode = i == 1;
            // "Dia" always opens on today (also when clicked again after browsing other days)
            if (!_monthMode) _day = DateTime.Today;
            Reload();
        }, stretch: false);
        _mode = items;
        foreach (var t in items) t.MinWidth = 72;
        bar.Children.Add(track);

        var prev = Theme.IconButton("", "Anterior", 11);
        prev.Click += (_, _) => Step(-1);
        var next = Theme.IconButton("", "Próximo", 11);
        next.Click += (_, _) => Step(1);
        _monthNav.Children.Add(prev);
        _monthNav.Children.Add(_period);
        _monthNav.Children.Add(next);
        _monthNav.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_monthNav, 1);
        bar.Children.Add(_monthNav);

        var addContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        addContent.Children.Add(Theme.Icon("\uE710", 12));
        addContent.Children.Add(new TextBlock { Text = "Adicionar linha" });
        var add = new Button { Content = addContent, Style = Theme.Style("SecondaryButtonStyle") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(add, "Adicionar linha");
        add.Click += (_, _) => AddRow();
        add.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.N, Modifiers = VirtualKeyModifiers.Control });
        Grid.SetColumn(add, 3);
        bar.Children.Add(add);

        var exportContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        exportContent.Children.Add(Theme.Icon("\uE896", 12));
        exportContent.Children.Add(new TextBlock { Text = "Exportar" });
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var (label, xlsx) in new[] { ("Mês inteiro (PDF)", false), ("Mês inteiro (XLSX)", true) })
        {
            var item = new MenuFlyoutItem { Text = label, Icon = new FontIcon { Glyph = xlsx ? "\uE80A" : "\uE8A5" } };
            item.Click += async (_, _) => await ExportAsync(false, xlsx);
            menu.Items.Add(item);
        }
        var extrasItem = new MenuFlyoutItem { Text = "Apenas extras do mês…", Icon = new FontIcon { Glyph = "\uE73A" } };
        extrasItem.Click += (_, _) => EnterSelection();
        menu.Items.Add(extrasItem);
        var export = new DropDownButton { Content = exportContent, Flyout = menu, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 5, 10, 6) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(export, "Exportar");
        Grid.SetColumn(export, 4);
        bar.Children.Add(export);
        root.Children.Add(bar);

        // ---- search + filters (the export ignores them) ----
        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _searchTimer = DispatcherQueue.CreateTimer();
        _searchTimer.Interval = TimeSpan.FromMilliseconds(200);
        _searchTimer.IsRepeating = false;
        _searchTimer.OnTick(this, static p => p.OnFiltersChanged());
        _search.TextChanged += (_, _) =>
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        };
        _search.QuerySubmitted += (_, _) =>
        {
            _searchTimer.Stop();
            OnFiltersChanged();
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_search, "Buscar");
        filters.Children.Add(_search);
        foreach (var t in TypeOptions) _typeFilter.Items.Add(t);
        _typeFilter.SelectedIndex = 0;
        _typeFilter.SelectionChanged += (_, _) => OnFiltersChanged();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_typeFilter, "Filtrar por tipo");
        filters.Children.Add(_typeFilter);
        _projectFilter.Items.Add(AllProjects);
        _projectFilter.SelectedIndex = 0;
        _projectFilter.SelectionChanged += (_, _) => OnFiltersChanged();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_projectFilter, "Filtrar por projeto");
        filters.Children.Add(_projectFilter);
        _clearFilters.VerticalAlignment = VerticalAlignment.Center;
        _clearFilters.Visibility = Visibility.Collapsed;
        _clearFilters.Click += (_, _) => ResetFilters();
        filters.Children.Add(_clearFilters);
        Grid.SetRow(filters, 1);
        root.Children.Add(filters);

        // ---- table ----
        var table = new Grid();
        // borderless text boxes inside the table (the row draws hover/focus); scoped to the table so the search box
        // in the toolbar keeps its normal look
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBorderBrush", "TextControlBorderBrushPointerOver" })
        {
            table.Resources[key] = new SolidColorBrush(Colors.Transparent);
        }
        table.Resources["TextControlBackgroundFocused"] = Theme.Get<Brush>("ControlFillBrush");
        table.Resources["TextControlPlaceholderForeground"] = Theme.TextTertiary;
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = RowGrid();
        string[] titles = ["", "Data", "Grupo", "Anotação", "Duração", "Tipo", "", ""];
        for (var i = 0; i < titles.Length; i++)
        {
            var t = Theme.Text(titles[i], "TertiaryCaptionTextStyle");
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(i is 3 or 1 or 4 ? 10 : 0, 0, 0, 0);
            Grid.SetColumn(t, i);
            header.Children.Add(t);
        }
        var headerHost = new Border
        {
            Child = header,
            Padding = new Thickness(8, 10, 8, 10),
            BorderBrush = Theme.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        table.Children.Add(headerHost);
        _rows.ItemTemplate = new RowFactory(this);
        _empty.Children.Add(Theme.Icon("", 22, Theme.TextTertiary));
        _empty.Children.Add(_emptyText);
        _empty.Visibility = Visibility.Collapsed;
        var rowsHost = new Grid();
        rowsHost.Children.Add(_rows);
        rowsHost.Children.Add(_empty);
        var scroller = new ScrollViewer { Content = rowsHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 4, 0, 4) };
        Grid.SetRow(scroller, 1);
        table.Children.Add(scroller);
        var tableCard = Theme.Card(table, new Thickness(6, 2, 6, 4));
        Grid.SetRow(tableCard, 2);
        root.Children.Add(tableCard);

        // ---- selection bar ("Apenas extras do mês") ----
        _selectionText.Style = Theme.Style("BodyStrongTextStyle");
        var selection = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        selection.Children.Add(_selectionText);
        selection.Children.Add(new Border { Width = 8 });
        selection.Children.Add(SelectionButton("Exportar PDF", "\uE8A5", true, async () => await ExportAsync(true, false)));
        selection.Children.Add(SelectionButton("Exportar XLSX", "\uE80A", true, async () => await ExportAsync(true, true)));
        selection.Children.Add(SelectionButton("Enviar selecionadas para o próximo mês", "\uE72A", true, SendSelectedAsync));
        selection.Children.Add(SelectionButton("Devolver à data real", "\uE72B", true, ReturnSelected));
        selection.Children.Add(SelectionButton("Selecionar não exportadas", "\uE762", false, () =>
        {
            _selected = _all.Where(l => l.Extra != ExtraType.Normal && !_exported.Contains(l.Id)).Select(l => l.Id).ToHashSet();
            ApplyFilter();
            return Task.CompletedTask;
        }));
        selection.Children.Add(SelectionButton("Cancelar", null, false, () =>
        {
            _selecting = false;
            ApplyFilter();
            return Task.CompletedTask;
        }));
        _selectionBar = Theme.Card(new ScrollViewer
        {
            Content = selection,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Disabled,
        }, new Thickness(12, 8, 12, 8));
        _selectionBar.Visibility = Visibility.Collapsed;
        Grid.SetRow(_selectionBar, 3);
        root.Children.Add(_selectionBar);

        // ---- footer ----
        var footer = new Grid { ColumnSpacing = 12 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_sync);
        left.Children.Add(_status);
        var undoContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        undoContent.Children.Add(Theme.Icon("\uE7A7", 12));
        undoContent.Children.Add(new TextBlock { Text = "Desfazer" });
        _undo.Content = undoContent;
        _undo.Style = Theme.Style("SecondaryButtonStyle");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_undo, "Desfazer");
        _undo.Click += (_, _) => UndoLast();
        left.Children.Add(_undo);
        footer.Children.Add(left);
        // "Dia": Claude Code time of the day vs the noted durations, above the totals
        var right = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_hoursLine);
        right.Children.Add(_totals);
        Grid.SetColumn(right, 1);
        footer.Children.Add(right);
        Grid.SetRow(footer, 4);
        root.Children.Add(footer);

        Content = root;
        // the store and the sync live as long as the app: subscribed only while shown, so a closed dashboard is not
        // kept alive by them; Loaded reads everything again (changes made while hidden were not heard)
        Loaded += (_, _) =>
        {
            _store.Changed += OnStoreChanged;
            if (App.Current?.Sheets is { } sheets) sheets.StatusChanged += OnSyncStatusChanged;
            Reload();
            PaintSync();
        };
        Unloaded += (_, _) =>
        {
            _store.Changed -= OnStoreChanged;
            if (App.Current?.Sheets is { } sheets) sheets.StatusChanged -= OnSyncStatusChanged;
        };
        _sync.Style = Theme.Style("SubtleButtonStyle");
        _sync.Click += async (_, _) =>
        {
            if (App.Current?.Sheets is { IsConfigured: true } s) await s.SyncAsync(manual: true);
            else App.Current?.OpenSettingsWindow("sheets");
        };
        PaintSync();
    }

    private volatile bool _reloadPending;

    /// <summary>Another source changed notes (quick note, checklist, sync): one reload per burst (our own saves are ignored).</summary>
    private void OnStoreChanged(object? source)
    {
        if (ReferenceEquals(source, this) || _reloadPending) return;
        _reloadPending = true;
        var queued = DispatcherQueue?.TryEnqueue(() =>
        {
            _reloadPending = false;
            // hidden: Loaded reloads
            if (IsLoaded) Reload(force: false);
        });
        if (queued != true) _reloadPending = false;
    }

    private void OnSyncStatusChanged() => DispatcherQueue?.TryEnqueue(PaintSync);

    private static Grid RowGrid()
    {
        var g = new Grid { ColumnSpacing = 6 };
        foreach (var c in Columns) g.ColumnDefinitions.Add(new ColumnDefinition { Width = c });
        return g;
    }

    private (DateTime From, DateTime To) Range() => _monthMode ? NoteSheet.Month(_month.Year, _month.Month) : (_day, _day.AddDays(1));

    /// <summary>‹ › : previous / next month in "Mês", previous / next day in "Dia".</summary>
    private void Step(int dir)
    {
        if (_monthMode) _month = _month.AddMonths(dir);
        else _day = _day.AddDays(dir);
        Reload();
    }

    public void Reload() => Reload(force: true);

    /// <param name="force">rebuild even if the rows did not change (after this page's own edits)</param>
    private void Reload(bool force)
    {
        // save the cell being edited first, so the rows read below already have it
        if (force) FinishEdit();
        var today = _day == DateTime.Today;
        _period.Text = _monthMode
            ? Capitalize(NoteSheet.MonthTitle(_month.Year, _month.Month))
            : (today ? "Hoje, " : "") + Capitalize(_day.ToString(today ? "dd/MM/yyyy" : "ddd, dd/MM/yyyy", PtBr).Replace(".", ""));
        var (from, to) = Range();
        List<NoteLine> entries;
        try
        {
            entries = _store.Range(from, to);
        }
        catch (Exception ex)
        {
            Log.Error("spreadsheet load failed", ex);
            entries = [];
        }
        var rows = NoteSheet.Rows(entries);
        // a sync that changed nothing in this period (or only other months) must not rebuild the table
        var key = $"{_monthMode}|{from:yyyyMMdd}|" + string.Join("\u001f", rows.Select(RowKey));
        if (!force && key == _shownKey) return;
        if (!force && _editing is not null)
        {
            // another source changed this period while a cell is being edited: save it, then read again
            FinishEdit();
            Reload(force: true);
            return;
        }
        _shownKey = key;
        _all = rows;
        try
        {
            _exported = _monthMode ? _store.Database.LoadExtrasExport(MonthKey(_month)) : [];
        }
        catch (Exception ex)
        {
            Log.Error("extras export load failed", ex);
            _exported = [];
        }
        if (_selecting && !_monthMode) _selecting = false;
        else if (_selecting && _selectionMonth != _month)
        {
            _selectionMonth = _month;
            _selected = NoteSheet.PreSelect(_all, App.Current?.Settings.ExtraLimitMinutes ?? 0);
        }
        else if (_selecting) _selected.IntersectWith(_all.Where(l => l.Extra != ExtraType.Normal).Select(l => l.Id));
        RefreshProjects();
        ApplyFilter();
        RefreshHours();
    }

    private static ComboBox FilterBox(double width) => new()
    {
        Width = width,
        MinHeight = 0,
        Padding = new Thickness(10, 5, 6, 6),
        CornerRadius = new CornerRadius(6),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private NoteFilter FilterFromControls()
    {
        var text = _search.Text?.Trim();
        var i = _typeFilter.SelectedIndex;
        ExtraType? type = i > 1 ? (ExtraType)(i - 2) : null;
        var project = _projectFilter.SelectedIndex > 0 ? _projectFilter.SelectedItem as string : null;
        return new NoteFilter(string.IsNullOrEmpty(text) ? null : text, type, project, OnlyExtras: i == 1);
    }

    /// <summary>Search text / type / project changed: refilter the rows already loaded (no database read).</summary>
    private void OnFiltersChanged()
    {
        if (_settingFilters) return;
        var f = FilterFromControls();
        if (f == _filter) return;
        _filter = f;
        ApplyFilter();
    }

    private void ResetFilters()
    {
        _searchTimer.Stop();
        _settingFilters = true;
        _search.Text = "";
        _typeFilter.SelectedIndex = 0;
        _projectFilter.SelectedIndex = 0;
        _settingFilters = false;
        if (_filter.IsEmpty) return;
        _filter = NoteFilter.None;
        ApplyFilter();
    }

    /// <summary>Project choices: "Todos" + the groups present in the period (+ the selected one, kept across periods).</summary>
    private void RefreshProjects()
    {
        var names = NoteSheet.Projects(_all);
        if (_filter.Project is { } p && !names.Contains(p, StringComparer.CurrentCultureIgnoreCase)) names.Insert(0, p);
        if (names.SequenceEqual(_projectNames)) return;
        _projectNames = names;
        _settingFilters = true;
        _projectFilter.Items.Clear();
        _projectFilter.Items.Add(AllProjects);
        foreach (var n in names) _projectFilter.Items.Add(n);
        var selected = _filter.Project is { } sel ? names.FindIndex(n => string.Equals(n, sel, StringComparison.CurrentCultureIgnoreCase)) + 1 : 0;
        _projectFilter.SelectedIndex = selected;
        _settingFilters = false;
    }

    /// <summary>Rebuilds the table from <see cref="_all"/> and the current filter.</summary>
    private void ApplyFilter()
    {
        FinishEdit();
        _shown = _filter.IsEmpty ? _all : NoteSheet.Filter(_all, _filter);
        _index.Clear();
        for (var i = 0; i < _shown.Count; i++) _index[_shown[i]] = i;
        _items = _monthMode ? NoteSheet.WithDayHeaders(_shown) : _shown.Cast<object>().ToList();
        var today = _day == DateTime.Today;
        _emptyText.Text = _all.Count > 0 ? "Nenhuma anotação corresponde à busca / aos filtros."
            : _monthMode ? "Nenhuma anotação neste mês." : today ? "Nenhuma anotação hoje." : "Nenhuma anotação neste dia.";
        _empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _clearFilters.Visibility = _filter.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        _rows.ItemsSource = _items;
        UpdateTotals();
        PaintSelection();
        ScheduleCollect();
    }

    private void FinishEdit()
    {
        var box = _editing;
        _editing = null;
        if (box is not null) Finish(box, true, 0);
    }

    /// <summary>"Dia": asks the hours service for the Claude Code time of the day shown (all projects).</summary>
    private async void RefreshHours()
    {
        var request = ++_hoursRequest;
        if (_monthMode || App.Current?.Hours is not { } hours)
        {
            PaintHours();
            return;
        }
        var day = _day;
        try
        {
            var report = await hours.BuildReportAsync(ReportPeriod.DayOf(day), null, null);
            if (request != _hoursRequest) return;
            _claudeMs = report.TotalMs;
            _claudeDay = day;
        }
        catch (Exception ex)
        {
            Log.Error("spreadsheet hours failed", ex);
            if (request != _hoursRequest) return;
            _claudeMs = null;
        }
        PaintHours();
    }

    /// <summary>"Claude Code neste dia: 6h30 · anotado: 4h00 · sem anotação: 2h30"; hidden without Claude Code time.</summary>
    private void PaintHours()
    {
        var text = !_monthMode && _claudeMs is { } ms && _claudeDay == _day ? NoteHours.DayLine(NoteHours.Balance(ms, _all)) : null;
        _hoursLine.Text = text ?? "";
        _hoursLine.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _collectTimer;

    /// <summary>
    /// The discarded rows are native XAML elements held by small managed wrappers: the .NET heap barely grows, so
    /// the GC may not run for a long time and the native memory piles up. Collect once, a moment after rebuilds, as a
    /// background GC so the UI thread is not stopped (the wrappers' finalizers then release the native elements).
    /// </summary>
    private void ScheduleCollect()
    {
        if (_collectTimer is null)
        {
            _collectTimer = DispatcherQueue.CreateTimer();
            _collectTimer.Interval = TimeSpan.FromSeconds(2);
            _collectTimer.IsRepeating = false;
            _collectTimer.Tick += (_, _) => GC.Collect(2, GCCollectionMode.Forced, blocking: false);
        }
        _collectTimer.Stop();
        _collectTimer.Start();
    }

    private static string RowKey(NoteLine l) =>
        $"{l.Id}\u001e{l.Date}\u001e{l.Text}\u001e{l.DurationMinutes}\u001e{(int)l.Extra}\u001e{l.Checked}\u001e{l.Group}\u001e{(int)l.Kind}";

    /// <summary>
    /// Builds a row only when the repeater brings it on screen. Holds the page weakly: the native repeater keeps this
    /// plain C# object alive by ref count, and a strong page reference would be a cycle the GC never frees.
    /// </summary>
    private sealed partial class RowFactory(SpreadsheetPage page) : IElementFactory
    {
        private readonly WeakReference<SpreadsheetPage> _page = new(page);

        public UIElement GetElement(ElementFactoryGetArgs args) => !_page.TryGetTarget(out var page) ? new Border() : args.Data switch
        {
            NoteDayHeader h => page.DayHeader(h),
            NoteLine line => page.Row(line, page._index.TryGetValue(line, out var i) ? i : 0),
            _ => new Border(),
        };

        public void RecycleElement(ElementFactoryRecycleArgs args)
        {
            // rows are rebuilt on demand; the old element is simply dropped
        }
    }

    private void UpdateTotals()
    {
        var t = NoteSheet.Totals(_shown);
        _totals.Children.Clear();
        _totals.Children.Add(TotalChip("Total", t.TotalMinutes, Theme.Get<Brush>("ControlFillBrush"), Theme.TextPrimary));
        _totals.Children.Add(TotalChip("Extra", t.ExtraMinutes, Theme.AccentSoft, Theme.Get<Brush>("AccentTextBrush")));
        _totals.Children.Add(TotalChip("Extra noturno", t.NightMinutes, Theme.Get<Brush>("NightSoftBrush"), Theme.Get<Brush>("NightBrush")));
        _totals.Children.Add(TotalChip("Extra FDS", t.WeekendMinutes, Theme.AccentSoft, Theme.Get<Brush>("AccentTextBrush")));
        _totals.Children.Add(TotalChip("Extra noturno FDS", t.WeekendNightMinutes, Theme.Get<Brush>("NightSoftBrush"), Theme.Get<Brush>("NightBrush")));
        if (_status.Text.Length == 0 || _status.Tag is null)
        {
            var noun = (_filter.IsEmpty ? _shown.Count : _all.Count) == 1 ? "anotação" : "anotações";
            _status.Text = _filter.IsEmpty ? $"{_shown.Count} {noun}" : $"{_shown.Count} de {_all.Count} {noun}";
            _status.Foreground = Theme.TextSecondary;
        }
        PaintHours();
    }

    /// <summary>Light, non-editable subtotal row above a day's rows ("Mês").</summary>
    private Border DayHeader(NoteDayHeader h)
    {
        var text = Theme.Text(NoteSheet.DayHeaderLabel(h), "CaptionTextStyle");
        text.FontWeight = FontWeights.SemiBold;
        text.Foreground = Theme.TextSecondary;
        text.VerticalAlignment = VerticalAlignment.Center;
        var first = _items.Count > 0 && ReferenceEquals(_items[0], h);
        return new Border
        {
            Child = text,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, first ? 0 : 8, 0, 1),
            CornerRadius = new CornerRadius(6),
            Background = Theme.Get<Brush>("ControlFillBrush"),
        };
    }

    private static Border TotalChip(string label, int minutes, Brush bg, Brush fg)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        p.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = fg, Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center });
        p.Children.Add(new TextBlock
        {
            Text = minutes > 0 ? NoteDurations.Format(minutes) : "00:00",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            FontFamily = Theme.DisplayFont,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return new Border { Background = bg, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 7), Child = p };
    }

    private UIElement Row(NoteLine line, int index)
    {
        var g = RowGrid();
        if (_selecting && line.Extra != ExtraType.Normal)
        {
            var box = TapTarget(0, g, new CornerRadius(4));
            box.Tag = line;
            PaintSelect(box, line);
            box.Tapped += OnSelectTapped;
        }
        else if (line.Checked)
        {
            var check = Theme.Icon("\uE73E", 11, Theme.Success);
            check.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(check);
        }

        Cell(line, NotesLogic.ParseDay(line.Date).ToString("dd/MM/yyyy", PtBr), 1, g, "dd/mm/aaaa", input =>
        {
            if (!DateTime.TryParseExact(input.Trim(), ["dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "d/M/yy", "dd/MM", "d/M"], PtBr, DateTimeStyles.None, out var d))
            {
                Invalid("Data inválida — use dd/mm/aaaa.");
                return NotesLogic.ParseDay(line.Date).ToString("dd/MM/yyyy", PtBr);
            }
            if (input.Trim().Length <= 5) d = new DateTime(NotesLogic.ParseDay(line.Date).Year, d.Month, d.Day);
            var key = NotesLogic.DayKey(d);
            if (key != line.Date)
            {
                line.Date = key;
                // the row moves to another position (or month): rebuild after the editor is gone
                DispatcherQueue.TryEnqueue(() => Commit(line, reload: true));
            }
            return d.ToString("dd/MM/yyyy", PtBr);
        });

        var group = Theme.Text(line.Group ?? "", "CaptionTextStyle");
        group.VerticalAlignment = VerticalAlignment.Center;
        group.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(group, 2);
        g.Children.Add(group);

        Cell(line, line.DisplayText, 3, g, null, input =>
        {
            var v = input.Trim();
            if (v.Length == 0) return line.DisplayText;
            var raw = line.Kind == NoteLineKind.Note ? "- " + v : v;
            if (raw != line.Text)
            {
                line.Text = raw;
                Commit(line);
            }
            return line.DisplayText;
        }, wrap: true);

        Cell(line, NoteDurations.Format(line.DurationMinutes), 4, g, "--:--", input =>
        {
            if (!NoteDurations.TryParse(input, out var m))
            {
                Invalid("Duração inválida — use hh:mm (2:30), ou minutos (150).");
                return NoteDurations.Format(line.DurationMinutes);
            }
            if (m != line.DurationMinutes)
            {
                line.DurationMinutes = m;
                Commit(line);
                UpdateTotals();
            }
            return NoteDurations.Format(m);
        }, alignRight: true);

        // plain tap targets instead of Buttons (like the cells, so a rebuilt month does not pile up controls)
        var type = TapTarget(5, g, new CornerRadius(11));
        type.HorizontalAlignment = HorizontalAlignment.Left;
        type.Tag = line;
        PaintType(type, line);
        type.Tapped += OnTypeTapped;

        // duplicate: a copy on the same day, right after this row, with its text in edit mode
        var duplicate = TapTarget(6, g, new CornerRadius(5));
        duplicate.Width = 28;
        duplicate.Height = 28;
        duplicate.Child = Theme.Icon("", 12, Theme.TextSecondary);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(duplicate, "Duplicar linha");
        duplicate.Tapped += (_, e) =>
        {
            e.Handled = true;
            DuplicateRow(line);
        };

        var delete = TapTarget(7, g, new CornerRadius(5));
        delete.Width = 28;
        delete.Height = 28;
        delete.Child = Theme.Icon("\uE74D", 12, Theme.TextSecondary);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(delete, "Excluir linha");
        delete.Tapped += async (_, e) =>
        {
            e.Handled = true;
            var preview = line.DisplayText.Length > 60 ? line.DisplayText[..60] + "…" : line.DisplayText;
            if (App.Current is not { } app || !await app.ConfirmAsync(null, "Excluir anotação", $"Excluir \"{preview}\"? Ela some também do checklist.", "Excluir")) return;
            var copy = line.Clone();
            copy.Id = 0; // deleted: undo stores it again as a new entry
            _store.Delete(line, this);
            OfferUndo([copy]);
            Reload();
        };

        // handlers use the sender (and the Tag) instead of capturing an element: C# shares one closure per scope, so a
        // lambda capturing any element here would make every handler of the row point back at it
        var resting = Missed(line) ? Theme.WarningSoft
            : index % 2 == 1 ? Theme.Get<Brush>("SubtleFillPressedBrush") : Theme.Transparent;
        var host = new Border { Child = g, Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(6), Background = resting };
        host.PointerEntered += (s, _) => ((Border)s).Background = Theme.SubtleHover;
        host.PointerExited += (s, _) => ((Border)s).Background = resting;
        return host;
    }

    /// <summary>An extra of the month shown left out of the month's last extras export (yellow row).</summary>
    private bool Missed(NoteLine line) =>
        _monthMode && _exported.Count > 0 && line.Extra != ExtraType.Normal && !_exported.Contains(line.Id);

    private static string MonthKey(DateTime month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private Button SelectionButton(string label, string? glyph, bool needsSelection, Func<Task> click)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (glyph is not null) content.Children.Add(Theme.Icon(glyph, 12));
        content.Children.Add(new TextBlock { Text = label });
        var b = new Button { Content = content, Style = Theme.Style(glyph is null ? "SubtleButtonStyle" : "SecondaryButtonStyle") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, label);
        b.Click += async (_, _) => await click();
        if (needsSelection) _needSelection.Add(b);
        return b;
    }

    /// <summary>Exportar › Apenas extras do mês: month view, only extras, boxes ticked up to the monthly limit.</summary>
    private void EnterSelection()
    {
        FinishEdit();
        _selecting = true;
        _selectionMonth = DateTime.MinValue; // the next reload pre-selects
        if (!_monthMode)
        {
            _month = new DateTime(_day.Year, _day.Month, 1);
            _mode[1].IsChecked = true; // reloads in "Mês"
        }
        _typeFilter.SelectedIndex = 1;
        Reload();
    }

    /// <summary>Bar shown in selection mode: "Selecionadas 38:00 de 40:00 · 12 notas"; actions need a selection.</summary>
    private void PaintSelection()
    {
        _selectionBar.Visibility = _selecting ? Visibility.Visible : Visibility.Collapsed;
        if (!_selecting) return;
        var picked = _all.Where(l => _selected.Contains(l.Id)).ToList();
        var minutes = picked.Sum(l => l.DurationMinutes ?? 0);
        var limit = App.Current?.Settings.ExtraLimitMinutes ?? 0;
        _selectionText.Text = $"Selecionadas {NoteDurations.Format(minutes)}" + (limit > 0 ? $" de {NoteDurations.Format(limit)}" : "") +
                              $" · {picked.Count} {(picked.Count == 1 ? "nota" : "notas")}";
        _selectionText.Foreground = limit > 0 && minutes > limit ? Theme.Warning : Theme.TextPrimary;
        foreach (var b in _needSelection) b.IsEnabled = picked.Count > 0;
    }

    private void PaintSelect(Border box, NoteLine line)
    {
        var on = _selected.Contains(line.Id);
        box.Child = Theme.Icon(on ? "\uE73A" : "\uE739", 14, on ? Theme.Get<Brush>("AccentTextBrush") : Theme.TextSecondary);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, on ? "Desmarcar da exportação" : "Marcar para exportar");
    }

    private void OnSelectTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Border { Tag: NoteLine line } box) return;
        if (!_selected.Remove(line.Id)) _selected.Add(line.Id);
        PaintSelect(box, line);
        PaintSelection();
    }

    /// <summary>Selected notes → day 01 of the next month, the real date in front of the text (the type follows it).</summary>
    private async Task SendSelectedAsync()
    {
        FinishEdit();
        var lines = _all.Where(l => _selected.Contains(l.Id)).ToList();
        if (lines.Count == 0 || App.Current is not { } app) return;
        var first = _month.AddMonths(1);
        var noun = lines.Count == 1 ? "nota" : "notas";
        var minutes = NoteDurations.Format(lines.Sum(l => l.DurationMinutes ?? 0));
        if (!await app.ConfirmAsync(null, "Enviar para o próximo mês",
                $"Enviar {lines.Count} {noun} ({minutes}) para {first:dd/MM/yyyy}? A data real entra no começo do texto e o tipo de extra é mantido.",
                "Enviar")) return;
        var copies = lines.Select(l => l.Clone()).ToList();
        try
        {
            _store.MoveToNextMonth(lines, this);
            OfferUndo(copies);
            _status.Tag = "ok";
            _status.Text = $"{lines.Count} {noun} {(lines.Count == 1 ? "enviada" : "enviadas")} para {first:dd/MM/yyyy}";
            _status.Foreground = Theme.Success;
        }
        catch (Exception ex)
        {
            Log.Error("move to next month failed", ex);
            _status.Tag = "error";
            _status.Text = "Falha ao enviar: " + ex.Message;
            _status.Foreground = Theme.Warning;
        }
        Reload();
    }

    /// <summary>Selected notes sent from the previous month (with "dd/mm/aaaa " in front) go back to that day.</summary>
    private Task ReturnSelected()
    {
        FinishEdit();
        var lines = _all.Where(l => _selected.Contains(l.Id) && NotesLogic.RealDay(l.Text) is not null).ToList();
        if (lines.Count == 0)
        {
            Invalid("Nenhuma das selecionadas tem a data real no começo do texto.");
            return Task.CompletedTask;
        }
        var copies = lines.Select(l => l.Clone()).ToList();
        try
        {
            var n = _store.ReturnToRealDay(lines, this);
            OfferUndo(copies);
            _status.Tag = "ok";
            _status.Text = $"{n} {(n == 1 ? "nota devolvida" : "notas devolvidas")} à data real";
            _status.Foreground = Theme.Success;
        }
        catch (Exception ex)
        {
            Log.Error("return to real day failed", ex);
            _status.Tag = "error";
            _status.Text = "Falha ao devolver: " + ex.Message;
            _status.Foreground = Theme.Warning;
        }
        Reload();
        return Task.CompletedTask;
    }

    private void OfferUndo(List<NoteLine> copies)
    {
        _undoCopies = copies;
        _undo.Visibility = Visibility.Visible;
    }

    /// <summary>Another edit after the action: undoing it would overwrite that edit.</summary>
    private void ClearUndo()
    {
        _undoCopies = null;
        _undo.Visibility = Visibility.Collapsed;
    }

    private void UndoLast()
    {
        FinishEdit();
        var copies = _undoCopies;
        ClearUndo();
        if (copies is null) return;
        try
        {
            _store.Restore(copies, this);
            _status.Tag = "ok";
            _status.Text = "Ação desfeita";
            _status.Foreground = Theme.Success;
        }
        catch (Exception ex)
        {
            Log.Error("undo failed", ex);
            _status.Tag = "error";
            _status.Text = "Falha ao desfazer: " + ex.Message;
            _status.Foreground = Theme.Warning;
        }
        Reload();
    }

    private static void PaintType(Border type, NoteLine line)
    {
        var (bg, fg, glyph) = line.Extra switch
        {
            ExtraType.Extra or ExtraType.ExtraFds => (Theme.AccentSoft, Theme.Get<Brush>("AccentTextBrush"), "\uE823"),
            ExtraType.ExtraNoturno or ExtraType.ExtraNoturnoFds => (Theme.Get<Brush>("NightSoftBrush"), Theme.Get<Brush>("NightBrush"), "\uE708"),
            _ => (Theme.Get<Brush>("ControlFillBrush"), Theme.TextSecondary, (string?)null),
        };
        var chip = Theme.Chip(NoteSheet.ExtraLabel(line.Extra), bg, fg, glyph);
        chip.Padding = new Thickness(9, 3, 10, 4);
        type.Child = chip;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(type, "Tipo: " + NoteSheet.ExtraLabel(line.Extra));
    }

    private void OnTypeTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Border { Tag: NoteLine line } type) return;
        line.Extra = NoteSheet.Next(line.Extra);
        PaintType(type, line);
        Commit(line);
        UpdateTotals();
    }

    /// <summary>What a cell needs, kept in its Tag so no handler has to capture the cell (or its text box).</summary>
    private sealed class CellState
    {
        public required NoteLine Line { get; init; }
        /// <summary>Editor index within the row: 0 = date, 1 = note text, 2 = duration.</summary>
        public required int Position { get; init; }
        public required Func<string, string> Commit { get; init; }
        public required string Current { get; set; }
        public string? Placeholder { get; init; }
        public bool Wrap { get; init; }
        public bool AlignRight { get; init; }
    }

    /// <summary>
    /// A table cell shown as plain text; a click opens a text box over it. Enter or leaving saves (the commit
    /// callback returns the text to show), Esc cancels, Tab / Shift+Tab move to the next / previous cell of the row,
    /// Ctrl+↑ / Ctrl+↓ to the same cell of the previous / next row.
    /// Only the cell being edited has a TextBox: WinUI did not free the memory of text boxes removed from the
    /// screen, and a month of rows rebuilt on every sync piled up gigabytes.
    /// </summary>
    private void Cell(NoteLine line, string value, int column, Grid g, string? placeholder, Func<string, string> commit, bool wrap = false, bool alignRight = false)
    {
        var state = new CellState
        {
            Line = line,
            Position = g.Children.Count(c => c is Border { Tag: CellState }),
            Commit = commit,
            Current = value,
            Placeholder = placeholder,
            Wrap = wrap,
            AlignRight = alignRight,
        };
        var cell = new Border
        {
            Child = ShownText(state),
            Padding = new Thickness(10, 7, 10, 7),
            CornerRadius = new CornerRadius(5),
            Background = Theme.Transparent,
            MinHeight = 32,
            Tag = state,
        };
        cell.PointerEntered += (s, _) => { if (((Border)s).Child is TextBlock) ((Border)s).Background = Theme.SubtlePressed; };
        cell.PointerExited += (s, _) => ((Border)s).Background = Theme.Transparent;
        cell.Tapped += OnCellTapped;
        Grid.SetColumn(cell, column);
        g.Children.Add(cell);
    }

    private static TextBlock ShownText(CellState s) => new()
    {
        Text = s.Current.Length > 0 ? s.Current : s.Placeholder ?? "",
        FontSize = 13,
        FontFamily = Theme.TextFont,
        Foreground = s.Current.Length > 0 ? Theme.TextPrimary : Theme.TextTertiary,
        TextWrapping = s.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextAlignment = s.AlignRight ? TextAlignment.Right : TextAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>The cell of a row (<see cref="Row"/>'s grid) with this editor index.</summary>
    private static Border? FindCell(Grid row, int position) =>
        row.Children.OfType<Border>().FirstOrDefault(b => b.Tag is CellState s && s.Position == position);

    private void OnCellTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Border { Child: TextBlock } cell) BeginEdit(cell);
    }

    private void BeginEdit(Border cell)
    {
        if (cell.Tag is not CellState state) return;
        var box = new TextBox
        {
            Text = state.Current,
            PlaceholderText = state.Placeholder ?? "",
            FontSize = 13,
            FontFamily = Theme.TextFont,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(9, 6, 9, 6),
            MinHeight = 0,
            VerticalAlignment = VerticalAlignment.Center,
            IsSpellCheckEnabled = false,
            TextWrapping = state.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextAlignment = state.AlignRight ? TextAlignment.Right : TextAlignment.Left,
        };
        box.LostFocus += OnEditorLostFocus;
        box.KeyDown += OnEditorKeyDown;
        // Ctrl+↑ / Ctrl+↓ before the text box uses the arrows to move the caret
        box.PreviewKeyDown += OnEditorPreviewKeyDown;
        box.Loaded += (s, _) =>
        {
            var b = (TextBox)s;
            b.Focus(FocusState.Programmatic);
            b.SelectAll();
        };
        cell.Child = box;
        // a rebuild (filter, Ctrl+N, reload) saves this cell first
        FinishEdit();
        _editing = box;
    }

    private void OnEditorLostFocus(object sender, RoutedEventArgs e) => Finish((TextBox)sender, true, 0);

    private void OnEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var box = (TextBox)sender;
        switch (e.Key)
        {
            case VirtualKey.Enter:
                e.Handled = true;
                Finish(box, true, 0);
                break;
            case VirtualKey.Escape:
                e.Handled = true;
                Finish(box, false, 0);
                break;
            case VirtualKey.Tab:
                e.Handled = true;
                Finish(box, true, shift ? -1 : 1);
                break;
        }
    }

    private void OnEditorPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Up or VirtualKey.Down)) return;
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!ctrl) return;
        e.Handled = true;
        Finish((TextBox)sender, true, 0, e.Key == VirtualKey.Up ? -1 : 1);
    }

    /// <summary>Closes the editor <paramref name="box"/> (once): saves it if asked, shows the text again and moves on.</summary>
    private void Finish(TextBox box, bool save, int move, int rowMove = 0)
    {
        // Tag marks a finished editor (its LostFocus comes after the swap below)
        if (box.Tag is true || box.Parent is not Border { Tag: CellState state } cell) return;
        box.Tag = true;
        if (ReferenceEquals(_editing, box)) _editing = null;
        if (save) state.Current = state.Commit(box.Text);
        cell.Child = ShownText(state);
        var position = state.Position;
        if (move != 0 && cell.Parent is Grid row && FindCell(row, position + move) is { } next) DispatcherQueue.TryEnqueue(() => BeginEdit(next));
        if (rowMove != 0)
        {
            var id = state.Line.Id;
            DispatcherQueue.TryEnqueue(() => EditAdjacent(id, position, rowMove));
        }
    }

    private static Border TapTarget(int column, Grid g, CornerRadius radius)
    {
        var b = new Border { CornerRadius = radius, Background = Theme.Transparent, VerticalAlignment = VerticalAlignment.Center };
        b.PointerEntered += (s, _) => ((Border)s).Background = Theme.SubtlePressed;
        b.PointerExited += (s, _) => ((Border)s).Background = Theme.Transparent;
        Grid.SetColumn(b, column);
        g.Children.Add(b);
        return b;
    }

    private void Invalid(string message)
    {
        _status.Text = message;
        _status.Foreground = Theme.Warning;
        _status.Tag = "error";
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(4);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            _status.Tag = null;
            _status.Text = "";
            UpdateTotals();
        };
        timer.Start();
    }

    private void Commit(NoteLine line, bool reload = false)
    {
        ClearUndo();
        try
        {
            _store.Save(line, this);
        }
        catch (Exception ex)
        {
            Log.Error("spreadsheet save failed", ex);
        }
        if (reload) Reload();
    }

    private void AddRow()
    {
        FinishEdit();
        ClearUndo();
        var today = DateTime.Today;
        // today → also in the checklist; another day (or month) → a sheet-only entry on the day shown
        var showsToday = _monthMode ? today.Year == _month.Year && today.Month == _month.Month : _day == today;
        NoteLine added;
        if (showsToday)
        {
            added = _store.AddQuick("Nova anotação", null, ExtraType.Normal, today, this);
        }
        else
        {
            var day = _monthMode ? _month : _day;
            added = new NoteLine { Text = "Nova anotação", Date = NotesLogic.DayKey(day), Live = false };
            _store.Save(added, this);
        }
        Reload();
        ShowAndEdit(added.Id, 1);
    }

    private void DuplicateRow(NoteLine line)
    {
        FinishEdit();
        ClearUndo();
        NoteLine copy;
        try
        {
            copy = _store.Duplicate(line, this);
        }
        catch (Exception ex)
        {
            Log.Error("spreadsheet duplicate failed", ex);
            return;
        }
        Reload();
        ShowAndEdit(copy.Id, 1);
    }

    /// <summary>Puts a cell of the row with this id in edit mode, clearing the filters if they hide the row.</summary>
    private void ShowAndEdit(long id, int editor)
    {
        var index = IndexOf(id);
        if (index < 0 && !_filter.IsEmpty)
        {
            ResetFilters();
            index = IndexOf(id);
        }
        EditAt(index, editor);
    }

    private int IndexOf(long id) => id == 0 ? -1 : _items.FindIndex(o => o is NoteLine l && l.Id == id);

    /// <summary>Ctrl+↑ / Ctrl+↓: the same cell of the previous / next row (day headers are skipped).</summary>
    private void EditAdjacent(long id, int editor, int direction)
    {
        var i = IndexOf(id);
        if (i < 0) return;
        for (i += direction; i >= 0 && i < _items.Count; i += direction)
        {
            if (_items[i] is not NoteLine) continue;
            EditAt(i, editor);
            return;
        }
    }

    /// <summary>Opens an editor of the repeater item at <paramref name="index"/> (created if it is off screen).</summary>
    private void EditAt(int index, int editor)
    {
        if (index < 0) return;
        var items = _items;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(items, _items) || index >= _items.Count) return;
            if (_rows.GetOrCreateElement(index) is not FrameworkElement element) return;
            element.StartBringIntoView();
            // editors of a row: 0 = date, 1 = note text, 2 = duration
            if (element is Border { Child: Grid row } && FindCell(row, editor) is { } cell) BeginEdit(cell);
        });
    }

    private async Task ExportAsync(bool onlyExtras, bool xlsx)
    {
        var month = _monthMode ? _month : new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var (from, to) = NoteSheet.Month(month.Year, month.Month);
        // extras: only the rows ticked in the selection mode (always on a month)
        var rows = onlyExtras ? NoteSheet.Rows(_all, true).Where(l => _selected.Contains(l.Id)).ToList() : NoteSheet.Rows(_store.Range(from, to));
        if (onlyExtras && rows.Count == 0) return;
        var ext = xlsx ? "xlsx" : "pdf";
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = Path.GetFileNameWithoutExtension(NoteSheet.FileName(month.Year, month.Month, onlyExtras, ext)),
            };
            picker.FileTypeChoices.Add(xlsx ? "Planilha do Excel" : "Documento PDF", [ "." + ext ]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _ownerHwnd());
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            var bytes = await Task.Run(() =>
            {
                using var ms = new MemoryStream();
                if (xlsx) NotesExport.ToXlsx(ms, rows, month.Year, month.Month, onlyExtras);
                else NotesExport.ToPdf(ms, rows, month.Year, month.Month, onlyExtras);
                return ms.ToArray();
            });
            await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
            if (onlyExtras)
            {
                _store.Database.SaveExtrasExport(MonthKey(month), rows.Select(r => r.Id));
                _exported = rows.Select(r => r.Id).ToHashSet();
                ApplyFilter(); // repaint the yellow rows
            }
            _status.Tag = "ok";
            _status.Text = $"Exportado: {file.Name} ({rows.Count} {(rows.Count == 1 ? "linha" : "linhas")})";
            _status.Foreground = Theme.Success;
        }
        catch (Exception ex)
        {
            Log.Error("export failed", ex);
            _status.Tag = "error";
            _status.Text = "Falha ao exportar: " + ex.Message;
            _status.Foreground = Theme.Warning;
        }
    }

    /// <summary>Google Sheets indicator (synced / pending / error); hidden when the sync is off.</summary>
    private void PaintSync()
    {
        var s = App.Current?.Sheets;
        if (s is null || !s.IsActive)
        {
            _sync.Visibility = Visibility.Collapsed;
            return;
        }
        _sync.Visibility = Visibility.Visible;
        var (text, kind) = s.Summary();
        var (bg, fg, glyph) = kind switch
        {
            "error" => (Theme.WarningSoft, Theme.Warning, "\uE7BA"),
            "pending" => (Theme.Get<Brush>("ControlFillBrush"), Theme.TextSecondary, "\uE895"),
            "offline" => (Theme.Get<Brush>("ControlFillBrush"), Theme.TextSecondary, "\uF384"),
            _ => (Theme.Get<Brush>("ControlFillBrush"), Theme.Success, "\uE73E"),
        };
        var chip = Theme.Chip("Sheets · " + (text.Length > 48 ? text[..48] + "…" : text), bg, fg, glyph);
        chip.Padding = new Thickness(9, 3, 10, 4);
        _sync.Content = chip;
        var tip = s.Offline
            ? "Sem conexão com o Google. Suas alterações ficam salvas no app e são enviadas assim que a conexão voltar" +
              (s.NextAttempt is { } at ? $" (próxima tentativa às {at:HH:mm:ss})." : ".")
            : s.LastError ?? s.Warning ?? text;
        ToolTipService.SetToolTip(_sync, tip + "\nClique para sincronizar agora.");
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], PtBr) + s[1..];
}
