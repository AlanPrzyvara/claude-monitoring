using System.Globalization;
using ClaudeMonitoring.Core;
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
        new(22), new(104), new(120), new(1, GridUnitType.Star), new(78), new(124), new(36),
    ];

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
    private List<NoteLine> _shown = [];

    public SpreadsheetPage(NotesStore store, Func<IntPtr> ownerHwnd)
    {
        _store = store;
        _ownerHwnd = ownerHwnd;
        _period.Style = Theme.Style("BodyStrongTextStyle");
        _status.Style = Theme.Style("CaptionTextStyle");

        // borderless text boxes inside the table (the row draws hover/focus)
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBorderBrush", "TextControlBorderBrushPointerOver" })
        {
            Resources[key] = new SolidColorBrush(Colors.Transparent);
        }
        Resources["TextControlBackgroundFocused"] = Theme.Get<Brush>("ControlFillBrush");
        Resources["TextControlPlaceholderForeground"] = Theme.TextTertiary;

        var root = new Grid { RowSpacing = 12 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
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
        Grid.SetColumn(add, 3);
        bar.Children.Add(add);

        var exportContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        exportContent.Children.Add(Theme.Icon("\uE896", 12));
        exportContent.Children.Add(new TextBlock { Text = "Exportar" });
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var (label, extras, xlsx) in new[]
                 {
                     ("Mês inteiro (PDF)", false, false), ("Mês inteiro (XLSX)", false, true),
                     ("Apenas extras do mês (PDF)", true, false), ("Apenas extras do mês (XLSX)", true, true),
                 })
        {
            var item = new MenuFlyoutItem { Text = label, Icon = new FontIcon { Glyph = xlsx ? "\uE80A" : "\uE8A5" } };
            item.Click += async (_, _) => await ExportAsync(extras, xlsx);
            menu.Items.Add(item);
        }
        var export = new DropDownButton { Content = exportContent, Flyout = menu, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 5, 10, 6) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(export, "Exportar");
        Grid.SetColumn(export, 4);
        bar.Children.Add(export);
        root.Children.Add(bar);

        // ---- table ----
        var table = new Grid();
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = RowGrid();
        string[] titles = ["", "Data", "Grupo", "Anotação", "Duração", "Tipo", ""];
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
        Grid.SetRow(tableCard, 1);
        root.Children.Add(tableCard);

        // ---- footer ----
        var footer = new Grid { ColumnSpacing = 12 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_sync);
        left.Children.Add(_status);
        footer.Children.Add(left);
        Grid.SetColumn(_totals, 1);
        footer.Children.Add(_totals);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        Content = root;
        _store.Changed += source =>
        {
            if (ReferenceEquals(source, this)) return;
            DispatcherQueue.TryEnqueue(() => Reload(force: false));
        };
        Loaded += (_, _) => Reload();
        _sync.Style = Theme.Style("SubtleButtonStyle");
        _sync.Click += async (_, _) =>
        {
            if (App.Current?.Sheets is { IsConfigured: true } s) await s.SyncAsync(manual: true);
            else App.Current?.OpenSettingsWindow("sheets");
        };
        if (App.Current?.Sheets is { } sheets) sheets.StatusChanged += () => DispatcherQueue.TryEnqueue(PaintSync);
        PaintSync();
    }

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
        _shownKey = key;
        _shown = rows;
        _index.Clear();
        for (var i = 0; i < _shown.Count; i++) _index[_shown[i]] = i;
        _emptyText.Text = _monthMode ? "Nenhuma anotação neste mês." : today ? "Nenhuma anotação hoje." : "Nenhuma anotação neste dia.";
        _empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _rows.ItemsSource = _shown.Cast<object>().ToList();
        UpdateTotals();
        ScheduleCollect();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _collectTimer;

    /// <summary>
    /// The discarded rows are native XAML elements held by small managed wrappers: the .NET heap barely grows, so
    /// the GC may not run for a long time and the native memory piles up. Collect once, a moment after rebuilds.
    /// </summary>
    private void ScheduleCollect()
    {
        if (_collectTimer is null)
        {
            _collectTimer = DispatcherQueue.CreateTimer();
            _collectTimer.Interval = TimeSpan.FromSeconds(2);
            _collectTimer.IsRepeating = false;
            _collectTimer.Tick += (_, _) =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            };
        }
        _collectTimer.Stop();
        _collectTimer.Start();
    }

    private static string RowKey(NoteLine l) =>
        $"{l.Id}\u001e{l.Date}\u001e{l.Text}\u001e{l.DurationMinutes}\u001e{(int)l.Extra}\u001e{l.Checked}\u001e{l.Group}\u001e{(int)l.Kind}";

    /// <summary>Builds a row only when the repeater brings it on screen.</summary>
    private sealed partial class RowFactory(SpreadsheetPage page) : IElementFactory
    {
        public UIElement GetElement(ElementFactoryGetArgs args)
        {
            var line = (NoteLine)args.Data;
            return page.Row(line, page._index.TryGetValue(line, out var i) ? i : 0);
        }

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
        if (_status.Text.Length == 0 || _status.Tag is null)
        {
            _status.Text = $"{_shown.Count} {(_shown.Count == 1 ? "anotação" : "anotações")}";
            _status.Foreground = Theme.TextSecondary;
        }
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
        if (line.Checked)
        {
            var check = Theme.Icon("\uE73E", 11, Theme.Success);
            check.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(check);
        }

        Cell(NotesLogic.ParseDay(line.Date).ToString("dd/MM/yyyy", PtBr), 1, g, "dd/mm/aaaa", input =>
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

        Cell(line.DisplayText, 3, g, null, input =>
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

        Cell(NoteDurations.Format(line.DurationMinutes), 4, g, "--:--", input =>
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
        void PaintType()
        {
            var (bg, fg, glyph) = line.Extra switch
            {
                ExtraType.Extra => (Theme.AccentSoft, Theme.Get<Brush>("AccentTextBrush"), "\uE823"),
                ExtraType.ExtraNoturno => (Theme.Get<Brush>("NightSoftBrush"), Theme.Get<Brush>("NightBrush"), "\uE708"),
                _ => (Theme.Get<Brush>("ControlFillBrush"), Theme.TextSecondary, (string?)null),
            };
            var chip = Theme.Chip(NoteSheet.ExtraLabel(line.Extra), bg, fg, glyph);
            chip.Padding = new Thickness(9, 3, 10, 4);
            type.Child = chip;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(type, "Tipo: " + NoteSheet.ExtraLabel(line.Extra));
        }
        PaintType();
        type.Tapped += (_, e) =>
        {
            e.Handled = true;
            line.Extra = NoteSheet.Next(line.Extra);
            PaintType();
            Commit(line);
            UpdateTotals();
        };

        var delete = TapTarget(6, g, new CornerRadius(5));
        delete.Width = 28;
        delete.Height = 28;
        delete.Child = Theme.Icon("\uE74D", 12, Theme.TextSecondary);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(delete, "Excluir linha");
        delete.Tapped += async (_, e) =>
        {
            e.Handled = true;
            var preview = line.DisplayText.Length > 60 ? line.DisplayText[..60] + "…" : line.DisplayText;
            if (App.Current is not { } app || !await app.ConfirmAsync(null, "Excluir anotação", $"Excluir \"{preview}\"? Ela some também do checklist.", "Excluir")) return;
            _store.Delete(line, this);
            Reload();
        };

        // handlers use the sender instead of capturing the row, so nothing points back at a discarded row
        var resting = index % 2 == 1 ? Theme.Get<Brush>("SubtleFillPressedBrush") : Theme.Transparent;
        var host = new Border { Child = g, Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(6), Background = resting };
        host.PointerEntered += (s, _) => ((Border)s).Background = Theme.SubtleHover;
        host.PointerExited += (s, _) => ((Border)s).Background = resting;        return host;
    }

    /// <summary>
    /// A table cell shown as plain text; a click opens a text box over it. Enter or leaving saves (the commit
    /// callback returns the text to show), Esc cancels, Tab / Shift+Tab move to the next / previous cell of the row.
    /// Only the cell being edited has a TextBox: WinUI did not free the memory of text boxes removed from the
    /// screen, and a month of rows rebuilt on every sync piled up gigabytes.
    /// </summary>
    private void Cell(string value, int column, Grid g, string? placeholder, Func<string, string> commit, bool wrap = false, bool alignRight = false)
    {
        var shown = new TextBlock
        {
            Text = value.Length > 0 ? value : placeholder ?? "",
            FontSize = 13,
            FontFamily = Theme.TextFont,
            Foreground = value.Length > 0 ? Theme.TextPrimary : Theme.TextTertiary,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = alignRight ? TextAlignment.Right : TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var cell = new Border
        {
            Child = shown,
            Padding = new Thickness(10, 7, 10, 7),
            CornerRadius = new CornerRadius(5),
            Background = Theme.Transparent,
            MinHeight = 32,
        };
        var current = value;
        var editors = g.Tag as List<Action> ?? [];
        g.Tag = editors;
        var position = editors.Count;

        void BeginEdit()
        {
            var box = new TextBox
            {
                Text = current,
                PlaceholderText = placeholder ?? "",
                FontSize = 13,
                FontFamily = Theme.TextFont,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(9, 6, 9, 6),
                MinHeight = 0,
                VerticalAlignment = VerticalAlignment.Center,
                IsSpellCheckEnabled = false,
                TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextAlignment = alignRight ? TextAlignment.Right : TextAlignment.Left,
            };
            var done = false;
            void Finish(bool save, int move)
            {
                if (done) return;
                done = true;
                if (save) current = commit(box.Text);
                shown.Text = current.Length > 0 ? current : placeholder ?? "";
                shown.Foreground = current.Length > 0 ? Theme.TextPrimary : Theme.TextTertiary;
                cell.Child = shown;
                var next = position + move;
                if (move != 0 && next >= 0 && next < editors.Count) DispatcherQueue.TryEnqueue(() => editors[next]());
            }
            box.LostFocus += (_, _) => Finish(true, 0);
            box.KeyDown += (_, e) =>
            {
                var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                switch (e.Key)
                {
                    case VirtualKey.Enter:
                        e.Handled = true;
                        Finish(true, 0);
                        break;
                    case VirtualKey.Escape:
                        e.Handled = true;
                        Finish(false, 0);
                        break;
                    case VirtualKey.Tab:
                        e.Handled = true;
                        Finish(true, shift ? -1 : 1);
                        break;
                }
            };
            cell.Child = box;
            box.Loaded += (_, _) =>
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            };
        }

        editors.Add(BeginEdit);
        cell.PointerEntered += (s, _) => { if (((Border)s).Child is TextBlock) ((Border)s).Background = Theme.SubtlePressed; };
        cell.PointerExited += (s, _) => ((Border)s).Background = Theme.Transparent;
        cell.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (cell.Child == shown) BeginEdit();
        };
        Grid.SetColumn(cell, column);
        g.Children.Add(cell);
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
        var today = DateTime.Today;
        // today → also in the checklist; another day (or month) → a sheet-only entry on the day shown
        var showsToday = _monthMode ? today.Year == _month.Year && today.Month == _month.Month : _day == today;
        if (showsToday)
        {
            _store.AddQuick("Nova anotação", null, ExtraType.Normal, today, this);
        }
        else
        {
            var day = _monthMode ? _month : _day;
            _store.Save(new NoteLine { Text = "Nova anotação", Date = NotesLogic.DayKey(day), Live = false }, this);
        }
        Reload();
        // focus the new row's text (the last "Nova anotação"); the repeater creates the row if it is off screen
        var index = _shown.FindLastIndex(l => l.DisplayText == "Nova anotação");
        if (index < 0) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_rows.GetOrCreateElement(index) is not FrameworkElement element) return;
            element.StartBringIntoView();
            // editors of a row: 0 = date, 1 = note text, 2 = duration
            if (element is Border { Child: Grid { Tag: List<Action> editors } } && editors.Count > 1) editors[1]();
        });
    }

    private async Task ExportAsync(bool onlyExtras, bool xlsx)
    {
        var month = _monthMode ? _month : new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var (from, to) = NoteSheet.Month(month.Year, month.Month);
        var rows = NoteSheet.Rows(_store.Range(from, to), onlyExtras);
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
            _ => (Theme.Get<Brush>("ControlFillBrush"), Theme.Success, "\uE73E"),
        };
        var chip = Theme.Chip("Sheets · " + (text.Length > 48 ? text[..48] + "…" : text), bg, fg, glyph);
        chip.Padding = new Thickness(9, 3, 10, 4);
        _sync.Content = chip;
        ToolTipService.SetToolTip(_sync, (s.LastError ?? s.Warning ?? text) + "\nClique para sincronizar agora.");
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], PtBr) + s[1..];
}
