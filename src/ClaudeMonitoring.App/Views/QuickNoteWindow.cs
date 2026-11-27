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
    private ExtraType _extra = ExtraType.Normal;
    private bool _saved;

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
        _duration.TextChanged += (_, _) => _error!.Visibility = Visibility.Collapsed;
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
        page.Measure(new Windows.Foundation.Size(DialogWidth, double.PositiveInfinity));
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var dpi = GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var size = new SizeInt32((int)Math.Ceiling(DialogWidth * scale), (int)Math.Ceiling((WindowChrome.TitleBarHeight + page.DesiredSize.Height + 8) * scale));
        AppWindow.Resize(size);
        Interop.NativeMethods.GetCursorPos(out var cursor);
        var area = DisplayArea.GetFromPoint(new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new PointInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 3));

        root.Loaded += (_, _) =>
        {
            _text.Focus(FocusState.Keyboard);
            _text.SelectAll();
        };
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
