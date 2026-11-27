using System.Globalization;
using ClaudeMonitoring.Core.Notes;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace ClaudeMonitoring.App.Views;

/// <summary>
/// "Notas" tab: continuous daily checklist. Enter = new line, Backspace on an empty line deletes it,
/// ↑/↓ navigate. "texto:" = group title, "- texto" = free note, otherwise a checkbox item.
/// ‹ › browse read-only history snapshots.
/// </summary>
public sealed partial class NotesView : UserControl
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly SolidColorBrush Grey = new(Color.FromArgb(255, 154, 154, 163));
    private static readonly SolidColorBrush Light = new(Color.FromArgb(255, 230, 230, 234));

    private readonly NotesStore _store;
    private readonly StackPanel _lines = new() { Spacing = 0 };
    private readonly TextBlock _title = new() { FontSize = 12, Foreground = Light, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _saveTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _dayTimer;
    private readonly List<Row> _rows = [];
    private NotesDocument _doc;
    private List<string> _history = [];
    private int _historyIndex = -1; // -1 = live

    private sealed class Row
    {
        public required NoteLine Line { get; init; }
        public required Grid Root { get; init; }
        public required CheckBox Check { get; init; }
        public required TextBlock Bullet { get; init; }
        public required TextBox Box { get; init; }
    }

    public NotesView(NotesStore store)
    {
        _store = store;
        Width = HoursView.ViewWidth;
        _doc = _store.LoadLive(DateTime.Today);

        _saveTimer = DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromSeconds(1);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => SaveNow();

        _dayTimer = DispatcherQueue.CreateTimer();
        _dayTimer.Interval = TimeSpan.FromMinutes(1);
        _dayTimer.Tick += (_, _) => CheckDay();

        Content = BuildLayout();
        Loaded += (_, _) =>
        {
            CheckDay();
            _dayTimer.Start();
        };
        Unloaded += (_, _) =>
        {
            _dayTimer.Stop();
            SaveNow();
        };
        ShowLive();
    }

    private UIElement BuildLayout()
    {
        var root = new StackPanel { Spacing = 6 };
        var nav = new Grid();
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var prev = NavButton("‹", -1);
        var next = NavButton("›", 1);
        Grid.SetColumn(_title, 1);
        Grid.SetColumn(next, 2);
        nav.Children.Add(prev);
        nav.Children.Add(_title);
        nav.Children.Add(next);
        root.Children.Add(nav);
        root.Children.Add(new ScrollViewer { Content = _lines, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        root.Children.Add(new TextBlock
        {
            Text = "Enter: nova linha · \"texto:\" grupo · \"- texto\" nota · itens marcados somem no dia seguinte",
            FontSize = 9,
            Foreground = Grey,
            TextWrapping = TextWrapping.Wrap,
        });
        return root;
    }

    private Button NavButton(string text, int dir)
    {
        var b = new Button { Content = text, FontSize = 14, Padding = new Thickness(10, 0, 10, 2), MinHeight = 0, Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0) };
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

    private void ShowLive()
    {
        _historyIndex = -1;
        _title.Text = "Hoje · " + DateTime.Today.ToString("ddd dd/MM", PtBr);
        _lines.Children.Clear();
        _rows.Clear();
        foreach (var line in _doc.Lines) AddRow(line, _rows.Count);
    }

    private Row AddRow(NoteLine line, int index)
    {
        var grid = new Grid { ColumnSpacing = 2 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var check = new CheckBox { IsChecked = line.Checked, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var bullet = new TextBlock { Text = "•", Foreground = Grey, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var box = new TextBox
        {
            Text = line.Text,
            FontSize = 12,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
            Padding = new Thickness(4, 3, 4, 3),
            MinHeight = 0,
        };
        Grid.SetColumn(box, 1);
        grid.Children.Add(check);
        grid.Children.Add(bullet);
        grid.Children.Add(box);
        var row = new Row { Line = line, Root = grid, Check = check, Bullet = bullet, Box = box };

        check.Click += (_, _) =>
        {
            line.Checked = check.IsChecked == true;
            ApplyStyle(row);
            MarkEdited();
        };
        box.TextChanged += (_, _) =>
        {
            if (line.Text == box.Text) return;
            line.Text = box.Text;
            ApplyStyle(row);
            MarkEdited();
        };
        box.PreviewKeyDown += (_, e) => OnKey(row, e);
        ApplyStyle(row);
        _lines.Children.Insert(index, grid);
        _rows.Insert(index, row);
        return row;
    }

    private static void ApplyStyle(Row row)
    {
        var kind = row.Line.Kind;
        row.Check.Visibility = kind == NoteLineKind.Item ? Visibility.Visible : Visibility.Collapsed;
        row.Bullet.Visibility = kind == NoteLineKind.Note ? Visibility.Visible : Visibility.Collapsed;
        row.Box.FontWeight = kind == NoteLineKind.Group ? FontWeights.SemiBold : FontWeights.Normal;
        row.Box.Opacity = kind == NoteLineKind.Item && row.Line.Checked ? 0.5 : 1;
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
                Focus(added, atEnd: true);
                MarkEdited();
                break;
            }
            case VirtualKey.Back when row.Box.Text.Length == 0 && _rows.Count > 1:
            {
                e.Handled = true;
                _doc.Lines.Remove(row.Line);
                _rows.RemoveAt(index);
                _lines.Children.Remove(row.Root);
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
            _store.SaveLive(_doc);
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
        _title.Text = date.ToString("ddd dd/MM/yyyy", PtBr) + " (histórico)";
        var snapshot = _store.LoadSnapshot(day);
        if (snapshot is null) return;
        foreach (var l in snapshot.Lines)
        {
            var prefix = l.Kind switch
            {
                NoteLineKind.Item => l.Checked ? "☑ " : "☐ ",
                NoteLineKind.Note => "• ",
                _ => "",
            };
            _lines.Children.Add(new TextBlock
            {
                Text = prefix + (l.Kind == NoteLineKind.Note ? l.Text.TrimStart('-', ' ') : l.Text),
                FontSize = 12,
                Foreground = l.Kind == NoteLineKind.Item && l.Checked ? Grey : Light,
                FontWeight = l.Kind == NoteLineKind.Group ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Margin = new Thickness(4, 2, 4, 2),
            });
        }
    }

    /// <summary>Flushes pending edits (called on app exit).</summary>
    public void Flush() => SaveNow();
}
