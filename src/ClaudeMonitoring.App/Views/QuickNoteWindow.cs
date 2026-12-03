using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Hours;
using ClaudeMonitoring.Core.Notes;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;

namespace ClaudeMonitoring.App.Views;

/// <summary>
/// "Nota rápida" popup (global shortcut): text pre-filled with the selection, optional duration and type.
/// Enter saves to today's notes, Shift+Enter adds a line, Esc cancels.
/// </summary>
public sealed partial class QuickNoteWindow : Window
{
    private const double DialogWidth = 500;

    private readonly NotesStore _store;
    private readonly TextBox _text;
    private readonly TextBox _duration;
    private readonly TextBlock _error;
    private readonly List<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton> _types;
    private readonly Border _suggestion = new() { Background = Theme.Transparent };
    private readonly StackPanel _page;
    private int? _suggestedMinutes;
    private ExtraType _extra = ExtraType.Normal;
    private bool _saved;
    private bool _closed;

    public event Action? Saved;

    public QuickNoteWindow(NotesStore store, string initialText, bool fromSelection)
    {
        _store = store;
        var root = WindowChrome.Apply(this, "Nota rápida", resizable: false);
        AppWindow.IsShownInSwitchers = true;
        if (AppWindow.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = true;

        var page = new StackPanel { Spacing = 12, Padding = new Thickness(22, 2, 22, 20) };
        var head = new StackPanel { Spacing = 2 };
        var title = Theme.Text("Nota rápida", "TitleTextStyle");
        title.FontSize = 18;
        title.FontFamily = Theme.DisplayFont;
        head.Children.Add(title);
        head.Children.Add(Theme.Text(fromSelection ? "Texto selecionado — salva nas notas de hoje." : "Salva nas notas de hoje.", "CaptionTextStyle"));
        page.Children.Add(head);

        _text = new TextBox
        {
            Text = initialText.Trim(),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 96,
            MaxHeight = 220,
            PlaceholderText = "Escreva a nota…",
            Style = Theme.Style("FieldTextBoxStyle"),
        };
        ScrollViewer.SetVerticalScrollBarVisibility(_text, ScrollBarVisibility.Auto);
        _text.PreviewKeyDown += OnTextKey;
        page.Children.Add(_text);

        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var durBox = new StackPanel { Spacing = 4 };
        durBox.Children.Add(Theme.Text("Duração", "CaptionTextStyle"));
        _duration = new TextBox { PlaceholderText = "hh:mm", Style = Theme.Style("FieldTextBoxStyle") };
        _duration.PreviewKeyDown += OnFieldKey;
        _duration.TextChanged += (_, _) =>
        {
            _error!.Visibility = Visibility.Collapsed;
            UpdateSuggestion();
        };
        durBox.Children.Add(_duration);
        row.Children.Add(durBox);
        var typeBox = new StackPanel { Spacing = 4 };
        typeBox.Children.Add(Theme.Text("Tipo", "CaptionTextStyle"));
        var (track, items) = Theme.Segmented(["Normal", "Extra", "Extra noturno"], 0, i => _extra = (ExtraType)i);
        _types = items;
        typeBox.Children.Add(track);
        Grid.SetColumn(typeBox, 1);
        row.Children.Add(typeBox);
        page.Children.Add(row);

        // filled in by LoadSuggestionAsync when Claude Code ran today for longer than the noted durations
        _suggestion.Visibility = Visibility.Collapsed;
        _suggestion.HorizontalAlignment = HorizontalAlignment.Left;
        _suggestion.Margin = new Thickness(0, -4, 0, 0);
        _suggestion.PointerEntered += (s, _) => ((UIElement)s).Opacity = 0.8;
        _suggestion.PointerExited += (s, _) => ((UIElement)s).Opacity = 1;
        _suggestion.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (_suggestedMinutes is not { } m) return;
            _duration.Text = NoteDurations.Format(m);
            _duration.Focus(FocusState.Keyboard);
            _duration.SelectionStart = _duration.Text.Length;
        };
        page.Children.Add(_suggestion);

        _error = Theme.Text("Duração inválida — use hh:mm (ex.: 1:30) ou minutos (ex.: 90).", "CaptionTextStyle");
        _error.Foreground = Theme.Warning;
        _error.Visibility = Visibility.Collapsed;
        page.Children.Add(_error);

        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var hint = Theme.Text("Enter salva · Shift+Enter nova linha · Esc cancela", "TertiaryCaptionTextStyle");
        hint.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(hint);
        var cancel = new Button { Content = "Cancelar", Style = Theme.Style("SecondaryButtonStyle") };
        cancel.Click += (_, _) => Close();
        Grid.SetColumn(cancel, 1);
        footer.Children.Add(cancel);
        var save = new Button { Content = "Salvar", Style = Theme.Style("PrimaryButtonStyle") };
        save.Click += (_, _) => Save();
        Grid.SetColumn(save, 2);
        footer.Children.Add(save);
        page.Children.Add(footer);

        Grid.SetRow(page, 1);
        root.Children.Add(page);
        root.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
        Content = root;

        // size to content, centred on the monitor under the mouse
        _page = page;
        var size = FitHeight();
        Interop.NativeMethods.GetCursorPos(out var cursor);
        var area = DisplayArea.GetFromPoint(new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new PointInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 3));

        root.Loaded += (_, _) =>
        {
            _text.Focus(FocusState.Keyboard);
            _text.SelectAll();
        };
        Closed += static (s, _) => ((QuickNoteWindow)s)._closed = true; // static: see DashboardWindow
        _ = LoadSuggestionAsync();
    }

    /// <summary>Resizes the window to the height of its content (keeps the position).</summary>
    private SizeInt32 FitHeight()
    {
        _page.Measure(new Windows.Foundation.Size(DialogWidth, double.PositiveInfinity));
        var dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var size = new SizeInt32((int)Math.Ceiling(DialogWidth * scale), (int)Math.Ceiling((WindowChrome.TitleBarHeight + _page.DesiredSize.Height + 8) * scale));
        AppWindow.Resize(size);
        return size;
    }

    /// <summary>
    /// "Sugestão: 2h30": Claude Code time of today (all projects) not covered by today's noted durations yet,
    /// offered while the duration is empty and only when it is at least 5 min.
    /// </summary>
    private async Task LoadSuggestionAsync()
    {
        if (App.Current?.Hours is not { } hours) return;
        try
        {
            var today = DateTime.Today;
            var report = await hours.BuildReportAsync(ReportPeriod.DayOf(today), null, null);
            var notes = await Task.Run(() => _store.Range(today, today.AddDays(1)));
            if (NoteHours.Suggestion(NoteHours.Balance(report.TotalMs, notes)) is not { } minutes || _saved || _closed) return;
            _suggestedMinutes = minutes;
            var chip = Theme.Chip($"Sugestão: {NoteHours.Short(minutes)} (tempo do Claude Code hoje ainda sem anotação)",
                Theme.AccentSoft, Theme.Get<Microsoft.UI.Xaml.Media.Brush>("AccentTextBrush"), "");
            chip.Padding = new Thickness(9, 4, 10, 5);
            _suggestion.Child = chip;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_suggestion, $"Usar sugestão de duração: {NoteHours.Short(minutes)}");
            UpdateSuggestion();
        }
        catch (Exception ex)
        {
            Log.Error("quick note suggestion failed", ex);
        }
    }

    private void UpdateSuggestion()
    {
        var show = _suggestedMinutes is not null && string.IsNullOrWhiteSpace(_duration.Text);
        var visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (_suggestion.Visibility == visibility) return;
        _suggestion.Visibility = visibility;
        if (!_saved && !_closed) FitHeight();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public void BringToFront()
    {
        Activate();
        Interop.NativeMethods.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        _text.Focus(FocusState.Keyboard);
    }

    private void OnTextKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Close();
            return;
        }
        if (e.Key != VirtualKey.Enter) return;
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (shift) return; // newline
        e.Handled = true;
        Save();
    }

    private void OnFieldKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Save();
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Save()
    {
        if (_saved) return;
        if (!NoteDurations.TryParse(_duration.Text, out var minutes))
        {
            _error.Visibility = Visibility.Visible;
            _duration.Focus(FocusState.Keyboard);
            return;
        }
        var text = _text.Text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (text.Length == 0)
        {
            _text.Focus(FocusState.Keyboard);
            return;
        }
        _saved = true;
        _store.AddQuick(text, minutes, _extra, DateTime.Today);
        Saved?.Invoke();
        Close();
    }
}
