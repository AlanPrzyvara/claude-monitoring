using System.Globalization;
using ClaudeMonitoring.Core.Notes;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Text;

namespace ClaudeMonitoring.App.Views;

/// <summary>
/// "Notas" tab: continuous daily checklist. Enter = new line, Backspace on an empty line deletes it,
/// ↑/↓ navigate. "texto:" = group title, "- texto" = free note, otherwise a checkbox item.
/// ‹ › browse read-only history snapshots.
/// </summary>
public sealed partial class NotesView : UserControl
{
    private const string Placeholder = "Escreva uma tarefa…";
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly NotesStore _store;
    private readonly StackPanel _lines = new() { Spacing = 1 };
    private readonly TextBlock _title = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _historyChip;
    private readonly TextBlock _hint;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _saveTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _dayTimer;
    private readonly List<Row> _rows = [];
    private NotesDocument _doc;
    private List<string> _history = [];
    private int _historyIndex = -1; // -1 = live

    private sealed class Row
    {
        public required NoteLine Line { get; init; }
        public required Border Root { get; init; }
        public required CheckBox Check { get; init; }
        public required TextBlock Bullet { get; init; }
        public required TextBox Box { get; init; }
    }

    /// <param name="width">fixed width (drawer) or null to stretch (dashboard)</param>
    public NotesView(NotesStore store, double? width = HoursView.ViewWidth)
    {
        _store = store;
        if (width is { } w) Width = w;
        else HorizontalAlignment = HorizontalAlignment.Stretch;
        _doc = _store.LoadLive(DateTime.Today);
        _title.Style = Theme.Style("BodyStrongTextStyle");
        _historyChip = Theme.Chip("histórico", Theme.WarningSoft, Theme.Warning, "\uE81C");
        _historyChip.Visibility = Visibility.Collapsed;
        _hint = Theme.Text("Enter nova linha  ·  \"texto:\" grupo  ·  \"- texto\" nota  ·  itens marcados somem no dia seguinte", "TertiaryCaptionTextStyle");
        _hint.FontSize = 10;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.Margin = new Thickness(4, 0, 4, 0);

        // borderless, transparent text boxes in every state (the row draws its own hover/focus fill)
        foreach (var key in new[]
                 {
                     "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
                     "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused",
                 })
        {
            Resources[key] = new SolidColorBrush(Colors.Transparent);
        }
        Resources["TextControlPlaceholderForeground"] = Theme.TextTertiary;
        Resources["TextControlPlaceholderForegroundPointerOver"] = Theme.TextTertiary;
        Resources["TextControlPlaceholderForegroundFocused"] = Theme.TextTertiary;
        Resources["TextControlForegroundFocused"] = Theme.TextPrimary;

        _saveTimer = DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromSeconds(1);
        _saveTimer.IsRepeating = false;
        _saveTimer.OnTick(this, static v => v.SaveNow());

        _dayTimer = DispatcherQueue.CreateTimer();
        _dayTimer.Interval = TimeSpan.FromMinutes(1);
        _dayTimer.OnTick(this, static v => v.CheckDay());

        Content = BuildLayout();
        // the store lives as long as the app: subscribed only while shown, so a closed dashboard is not kept alive
        Loaded += (_, _) =>
        {
            _store.Changed += OnStoreChanged;
            // changes made while hidden were not heard
            if (_stale) ReloadFromStore();
            _stale = false;
            CheckDay();
            _dayTimer.Start();
        };
        Unloaded += (_, _) =>
        {
            _store.Changed -= OnStoreChanged;
            _stale = true;
            _dayTimer.Stop();
            SaveNow();
        };
        ShowLive();
    }

    private bool _stale;
    private volatile bool _reloadPending;

    /// <summary>Quick notes / spreadsheet edits / sync: reload the checklist once per burst (our own saves are ignored).</summary>
    private void OnStoreChanged(object? source)
    {
        if (ReferenceEquals(source, this) || _reloadPending) return;
        _reloadPending = true;
        var queued = DispatcherQueue?.TryEnqueue(() =>
        {
            _reloadPending = false;
            if (IsLoaded) ReloadFromStore();
            else _stale = true;
        });
        if (queued != true) _reloadPending = false;
    }

    private UIElement BuildLayout()
    {
        var root = new StackPanel { Spacing = 8 };
        var nav = new Grid();
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var prev = NavButton("\uE76B", "Dia anterior (histórico)", -1);
        var next = NavButton("\uE76C", "Próximo dia", 1);
        var center = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        center.Children.Add(_title);
        center.Children.Add(_historyChip);
        Grid.SetColumn(center, 1);
        Grid.SetColumn(next, 2);
        nav.Children.Add(prev);
        nav.Children.Add(center);
        nav.Children.Add(next);
        root.Children.Add(nav);

        var scroller = new ScrollViewer
        {
            Content = _lines,
            MaxHeight = double.IsNaN(Width) ? 640 : 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        root.Children.Add(Theme.Card(scroller, new Thickness(4, 4, 4, 4)));
        root.Children.Add(_hint);
        return root;
    }

    private Button NavButton(string glyph, string tooltip, int dir)
    {
        var b = Theme.IconButton(glyph, tooltip, 11);
        b.Click += (_, _) => Navigate(dir);
        return b;
    }

    private void Navigate(int dir)
    {
        SaveNow();
        _history = _store.SnapshotDays().Where(d => d != _doc.Day).ToList();
        if (_history.Count == 0) return;
        var idx = _historyIndex < 0 ? _history.Count : _historyIndex;
        idx += dir;
        if (idx >= _history.Count)
        {
            ShowLive();
            return;
        }
        idx = Math.Max(0, idx);
        _historyIndex = idx;
        ShowHistory(_history[idx]);
    }

    private void CheckDay()
    {
        var before = _doc;
        _doc = _store.EnsureToday(_doc, DateTime.Today);
        if (!ReferenceEquals(before, _doc) && _historyIndex < 0) ShowLive();
    }

    // ---------- live editing ----------

    private void ReloadFromStore()
    {
        if (_saveTimer.IsRunning) SaveNow();
        _doc = _store.LoadLive(DateTime.Today);
        if (_historyIndex < 0) ShowLive();
    }

    private void ShowLive()
    {
        _historyIndex = -1;
        _title.Text = "Hoje · " + DateTime.Today.ToString("ddd dd/MM", PtBr).Replace(".", "");
        _historyChip.Visibility = Visibility.Collapsed;
        _hint.Visibility = Visibility.Visible;
        _lines.Children.Clear();
        _rows.Clear();
        foreach (var line in _doc.Lines) AddRow(line, _rows.Count);
        UpdatePlaceholders();
    }

    private Row AddRow(NoteLine line, int index)
    {
        var grid = new Grid { ColumnSpacing = 0 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // duration / extra set by a quick note or in the spreadsheet
        if (line.DurationMinutes is not null || line.Extra != ExtraType.Normal)
        {
            var info = string.Join(" · ", new[] { NoteDurations.Format(line.DurationMinutes), line.Extra == ExtraType.Normal ? "" : NoteSheet.ExtraLabel(line.Extra) }.Where(x => x.Length > 0));
            var chip = Theme.Chip(info, line.Extra == ExtraType.Normal ? Theme.Get<Brush>("ControlFillBrush") : ExtraChipBrush(line.Extra),
                line.Extra == ExtraType.Normal ? Theme.TextSecondary : Theme.TextPrimary);
            chip.Margin = new Thickness(4, 0, 4, 0);
            Grid.SetColumn(chip, 2);
            grid.Children.Add(chip);
        }
        var check = new CheckBox
        {
            IsChecked = line.Checked,
            MinWidth = 0,
            MinHeight = 0,
            Width = 20,
            Height = 20,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var bullet = new TextBlock
        {
            Text = "•",
            FontSize = 14,
            Foreground = Theme.TextTertiary,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var box = new TextBox
        {
            Text = line.Text,
            FontSize = 13,
            FontFamily = Theme.TextFont,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 5, 6, 5),
            MinHeight = 0,
            TextWrapping = TextWrapping.Wrap,
            IsSpellCheckEnabled = false,
        };
        Grid.SetColumn(box, 1);
        grid.Children.Add(check);
        grid.Children.Add(bullet);
        grid.Children.Add(box);
        var host = new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2, 0, 2, 0),
            Background = Theme.Transparent,
            BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(83) },
        };
        var row = new Row { Line = line, Root = host, Check = check, Bullet = bullet, Box = box };

        // The handlers find their row from the sender (RowOf) instead of capturing host / box / check / row: an element
        // whose own handler points back at it is never freed, and every rebuilt checklist stayed in memory.
        host.PointerEntered += OnRowPointerEntered;
        host.PointerExited += OnRowPointerExited;
        box.GotFocus += OnBoxGotFocus;
        box.LostFocus += OnBoxLostFocus;
        check.Click += OnCheckClick;
        box.TextChanged += OnBoxTextChanged;
        box.PreviewKeyDown += OnBoxKey;
        ApplyStyle(row);
        _lines.Children.Insert(index, host);
        _rows.Insert(index, row);
        return row;
    }

    /// <summary>The live row that owns an element (its host border, text box or check box).</summary>
    private Row? RowOf(object sender)
    {
        foreach (var r in _rows)
        {
            if (ReferenceEquals(r.Root, sender) || ReferenceEquals(r.Box, sender) || ReferenceEquals(r.Check, sender)) return r;
        }
        return null;
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        var host = (Border)sender;
        if (RowOf(sender) is not { } row || !ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), row.Box)) host.Background = Theme.SubtlePressed;
    }

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e)
    {
        var host = (Border)sender;
        if (RowOf(sender) is not { } row || !ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), row.Box)) host.Background = Theme.Transparent;
    }

    private void OnBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) row.Root.Background = Theme.SubtleHover;
        ((TextBox)sender).PlaceholderText = Placeholder;
    }

    private void OnBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) row.Root.Background = Theme.Transparent;
        UpdatePlaceholders();
    }

    private void OnCheckClick(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        row.Line.Checked = row.Check.IsChecked == true;
        ApplyStyle(row);
        MarkEdited();
    }

    private void OnBoxTextChanged(object sender, TextChangedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var text = ((TextBox)sender).Text;
        if (row.Line.Text == text) return;
        row.Line.Text = text;
        ApplyStyle(row);
        MarkEdited();
    }

    private void OnBoxKey(object sender, KeyRoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) OnKey(row, e);
    }

    private void UpdatePlaceholders()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            _rows[i].Box.PlaceholderText = _rows.Count == 1 ? Placeholder : "";
        }
    }

    private static void ApplyStyle(Row row)
    {
        var kind = row.Line.Kind;
        row.Check.Visibility = kind == NoteLineKind.Item ? Visibility.Visible : Visibility.Collapsed;
        row.Bullet.Visibility = kind == NoteLineKind.Note ? Visibility.Visible : Visibility.Collapsed;
        row.Box.FontWeight = kind == NoteLineKind.Group ? FontWeights.SemiBold : FontWeights.Normal;
        row.Box.Opacity = kind == NoteLineKind.Item && row.Line.Checked ? 0.45 : 1;
        row.Root.Margin = kind == NoteLineKind.Group ? new Thickness(0, 4, 0, 0) : new Thickness(0);
        // group titles start at the left edge (no checkbox gutter)
        Grid.SetColumn(row.Box, kind == NoteLineKind.Group ? 0 : 1);
        Grid.SetColumnSpan(row.Box, kind == NoteLineKind.Group ? 2 : 1);
        row.Box.Padding = kind == NoteLineKind.Group ? new Thickness(8, 6, 6, 3) : new Thickness(2, 5, 6, 5);
    }

    private void OnKey(Row row, KeyRoutedEventArgs e)
    {
        var index = _rows.IndexOf(row);
        switch (e.Key)
        {
            case VirtualKey.Enter:
            {
                e.Handled = true;
                var newLine = new NoteLine();
                // keep "- " notes going
                if (row.Line.Kind == NoteLineKind.Note) newLine.Text = "- ";
                _doc.Lines.Insert(index + 1, newLine);
                var added = AddRow(newLine, index + 1);
                UpdatePlaceholders();
                Focus(added, atEnd: true);
                MarkEdited();
                break;
            }
            case VirtualKey.Back when row.Box.Text.Length == 0 && _rows.Count > 1:
            {
                e.Handled = true;
                _doc.Lines.Remove(row.Line);
                _store.Delete(row.Line, this);
                _rows.RemoveAt(index);
                _lines.Children.Remove(row.Root);
                UpdatePlaceholders();
                Focus(_rows[Math.Max(0, index - 1)], atEnd: true);
                MarkEdited();
                break;
            }
            case VirtualKey.Up when index > 0:
                e.Handled = true;
                Focus(_rows[index - 1], atEnd: true);
                break;
            case VirtualKey.Down when index < _rows.Count - 1:
                e.Handled = true;
                Focus(_rows[index + 1], atEnd: true);
                break;
        }
    }

    private static void Focus(Row row, bool atEnd)
    {
        row.Box.Focus(FocusState.Keyboard);
        if (atEnd) row.Box.SelectionStart = row.Box.Text.Length;
    }

    private void MarkEdited()
    {
        _doc.Edited = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        if (_historyIndex >= 0) return;
        try
        {
            _store.SaveLive(_doc, this);
        }
        catch (Exception ex)
        {
            Core.Log.Error("notes save failed", ex);
        }
    }

    // ---------- history (read-only) ----------

    private void ShowHistory(string day)
    {
        _lines.Children.Clear();
        _rows.Clear();
        var date = DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        _title.Text = date.ToString("ddd dd/MM/yyyy", PtBr).Replace(".", "");
        _historyChip.Visibility = Visibility.Visible;
        _hint.Visibility = Visibility.Collapsed;
        var snapshot = _store.LoadSnapshot(day);
        if (snapshot is null) return;
        foreach (var l in snapshot.Lines)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            UIElement? marker = l.Kind switch
            {
                NoteLineKind.Item => CheckMark(l.Checked),
                NoteLineKind.Note => new TextBlock { Text = "•", FontSize = 14, Foreground = Theme.TextTertiary, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                _ => null,
            };
            if (marker is not null) grid.Children.Add(marker);
            var text = new TextBlock
            {
                Text = l.Kind == NoteLineKind.Note ? l.Text.TrimStart('-', ' ') : l.Text,
                FontSize = 13,
                FontFamily = Theme.TextFont,
                Foreground = l.Kind == NoteLineKind.Item && l.Checked ? Theme.TextTertiary : Theme.TextPrimary,
                FontWeight = l.Kind == NoteLineKind.Group ? FontWeights.SemiBold : FontWeights.Normal,
                TextDecorations = l.Kind == NoteLineKind.Item && l.Checked ? TextDecorations.Strikethrough : TextDecorations.None,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Margin = new Thickness(2, 5, 6, 5),
            };
            Grid.SetColumn(text, l.Kind == NoteLineKind.Group ? 0 : 1);
            Grid.SetColumnSpan(text, l.Kind == NoteLineKind.Group ? 2 : 1);
            if (l.Kind == NoteLineKind.Group) text.Margin = new Thickness(8, 6, 6, 3);
            grid.Children.Add(text);
            _lines.Children.Add(new Border { Child = grid, Padding = new Thickness(2, 0, 2, 0), Margin = l.Kind == NoteLineKind.Group ? new Thickness(0, 4, 0, 0) : new Thickness(0) });
        }
    }

    private static Border CheckMark(bool isChecked) => new()
    {
        Width = 16,
        Height = 16,
        CornerRadius = new CornerRadius(4),
        BorderThickness = new Thickness(isChecked ? 0 : 1),
        BorderBrush = Theme.TextTertiary,
        Background = isChecked ? Theme.Accent : Theme.Transparent,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Child = isChecked ? Theme.Icon("\uE73E", 10, Theme.Get<Brush>("TextOnAccentBrush")) : null,
    };

    internal static Brush ExtraChipBrush(ExtraType t) => t switch
    {
        ExtraType.Extra or ExtraType.ExtraFds => Theme.AccentSoft,
        ExtraType.ExtraNoturno or ExtraType.ExtraNoturnoFds => Theme.Get<Brush>("NightSoftBrush"),
        _ => Theme.Get<Brush>("ControlFillBrush"),
    };

    /// <summary>Flushes pending edits (called on app exit).</summary>
    public void Flush() => SaveNow();
}
