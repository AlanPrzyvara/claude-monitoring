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
    private readonly StackPanel _rows = new() { Spacing = 1 };
    private readonly TextBlock _period = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 150, TextAlignment = TextAlignment.Center };
    private readonly StackPanel _monthNav = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly StackPanel _totals = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly List<ToggleButton> _mode;
    private readonly Button _sync = new() { Padding = new Thickness(0), CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Center };
    private bool _monthMode = true;
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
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
        var (track, items) = Theme.Segmented(["Hoje", "Mês"], 1, i =>
        {
            _monthMode = i == 1;
            Reload();
        }, stretch: false);
        _mode = items;
        foreach (var t in items) t.MinWidth = 72;
        bar.Children.Add(track);

        var prev = Theme.IconButton("\uE76B", "Mês anterior", 11);
        prev.Click += (_, _) => { _month = _month.AddMonths(-1); Reload(); };
        var next = Theme.IconButton("\uE76C", "Próximo mês", 11);
        next.Click += (_, _) => { _month = _month.AddMonths(1); Reload(); };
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
        var scroller = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 4, 0, 4) };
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
            DispatcherQueue.TryEnqueue(Reload);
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

    private (DateTime From, DateTime To) Range() => _monthMode ? NoteSheet.Month(_month.Year, _month.Month) : (DateTime.Today, DateTime.Today.AddDays(1));

    public void Reload()
    {
        _monthNav.Visibility = _monthMode ? Visibility.Visible : Visibility.Collapsed;
        _period.Text = Capitalize(NoteSheet.MonthTitle(_month.Year, _month.Month));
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
        _shown = NoteSheet.Rows(entries);
        _rows.Children.Clear();
        if (_shown.Count == 0)
        {
            var empty = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 40) };
            empty.Children.Add(Theme.Icon("\uE80A", 22, Theme.TextTertiary));
            empty.Children.Add(Theme.Text(_monthMode ? "Nenhuma anotação neste mês." : "Nenhuma anotação hoje.", "CaptionTextStyle"));
            _rows.Children.Add(empty);
        }
        for (var i = 0; i < _shown.Count; i++) _rows.Children.Add(Row(_shown[i], i));
        UpdateTotals();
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
            ToolTipService.SetToolTip(check, "Marcado no checklist");
            g.Children.Add(check);
        }

        var date = Cell(NotesLogic.ParseDay(line.Date).ToString("dd/MM/yyyy", PtBr), 1, g);
        date.PlaceholderText = "dd/mm/aaaa";
        date.LostFocus += (_, _) =>
        {
            if (DateTime.TryParseExact(date.Text.Trim(), ["dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "d/M/yy", "dd/MM", "d/M"], PtBr, DateTimeStyles.None, out var d))
            {
                if (date.Text.Trim().Length <= 5) d = new DateTime(NotesLogic.ParseDay(line.Date).Year, d.Month, d.Day);
                var key = NotesLogic.DayKey(d);
                date.Text = d.ToString("dd/MM/yyyy", PtBr);
                if (key == line.Date) return;
                line.Date = key;
                Commit(line, reload: true);
            }
            else
            {
                Invalid(date, "Data inválida — use dd/mm/aaaa.");
                date.Text = NotesLogic.ParseDay(line.Date).ToString("dd/MM/yyyy", PtBr);
            }
        };

        var group = Theme.Text(line.Group ?? "", "CaptionTextStyle");
        group.VerticalAlignment = VerticalAlignment.Center;
        group.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(group, 2);
        g.Children.Add(group);

        var text = Cell(line.DisplayText, 3, g);
        text.TextWrapping = TextWrapping.Wrap;
        text.AcceptsReturn = false;
        text.LostFocus += (_, _) =>
        {
            var v = text.Text.Trim();
            if (v.Length == 0)
            {
                text.Text = line.DisplayText;
                return;
            }
            var raw = line.Kind == NoteLineKind.Note ? "- " + v : v;
            if (raw == line.Text) return;
            line.Text = raw;
            Commit(line);
        };

        var dur = Cell(NoteDurations.Format(line.DurationMinutes), 4, g);
        dur.PlaceholderText = "--:--";
        dur.TextAlignment = TextAlignment.Right;
        dur.LostFocus += (_, _) =>
        {
            if (!NoteDurations.TryParse(dur.Text, out var m))
            {
                Invalid(dur, "Duração inválida — use hh:mm (2:30), ou minutos (150).");
                dur.Text = NoteDurations.Format(line.DurationMinutes);
                return;
            }
            dur.Text = NoteDurations.Format(m);
            if (m == line.DurationMinutes) return;
            line.DurationMinutes = m;
            Commit(line);
            UpdateTotals();
        };

        var type = new Button
        {
            Style = Theme.Style("SubtleButtonStyle"),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(11),
        };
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
            type.Content = chip;
            ToolTipService.SetToolTip(type, "Clique para alternar: Normal → Extra → Extra noturno");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(type, "Tipo: " + NoteSheet.ExtraLabel(line.Extra));
        }
        PaintType();
        type.Click += (_, _) =>
        {
            line.Extra = NoteSheet.Next(line.Extra);
            PaintType();
            Commit(line);
            UpdateTotals();
        };
        Grid.SetColumn(type, 5);
        g.Children.Add(type);

        var delete = Theme.IconButton("\uE74D", "Excluir linha", 12);
        delete.Width = 28;
        delete.Height = 28;
        delete.Click += async (_, _) =>
        {
            var preview = line.DisplayText.Length > 60 ? line.DisplayText[..60] + "…" : line.DisplayText;
            if (App.Current is not { } app || !await app.ConfirmAsync(null, "Excluir anotação", $"Excluir \"{preview}\"? Ela some também do checklist.", "Excluir")) return;
            _store.Delete(line, this);
            Reload();
        };
        Grid.SetColumn(delete, 6);
        g.Children.Add(delete);

        var host = HoursView.HoverRow(g, new Thickness(8, 2, 8, 2));
        if (index % 2 == 1)
        {
            host.Background = Theme.Get<Brush>("SubtleFillPressedBrush");
        }
        return host;
    }

    private static TextBox Cell(string value, int column, Grid g)
    {
        var t = new TextBox
        {
            Text = value,
            FontSize = 13,
            FontFamily = Theme.TextFont,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 6, 8, 6),
            MinHeight = 0,
            VerticalAlignment = VerticalAlignment.Center,
            IsSpellCheckEnabled = false,
        };
        t.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                // move focus away to commit
                FocusManager.TryMoveFocus(FocusNavigationDirection.Next);
            }
        };
        Grid.SetColumn(t, column);
        g.Children.Add(t);
        return t;
    }

    private void Invalid(Control c, string message)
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
        var inShownMonth = !_monthMode || (today.Year == _month.Year && today.Month == _month.Month);
        if (inShownMonth)
        {
            _store.AddQuick("Nova anotação", null, ExtraType.Normal, today, this);
        }
        else
        {
            _store.Save(new NoteLine { Text = "Nova anotação", Date = NotesLogic.DayKey(_month), Live = false }, this);
        }
        Reload();
        // focus the new row's text (last row of its date; simplest: the last "Nova anotação")
        DispatcherQueue.TryEnqueue(() =>
        {
            foreach (var child in _rows.Children.Reverse())
            {
                if (child is Border { Child: Grid g } && g.Children.OfType<TextBox>().FirstOrDefault(t => Grid.GetColumn(t) == 3 && t.Text == "Nova anotação") is { } box)
                {
                    box.Focus(FocusState.Programmatic);
                    box.SelectAll();
                    box.StartBringIntoView();
                    break;
                }
            }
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
