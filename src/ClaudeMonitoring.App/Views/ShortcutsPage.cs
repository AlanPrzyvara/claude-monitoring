using System.Runtime.InteropServices;
using ClaudeMonitoring.Core.Accounts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Atalhos" section of the settings window: global shortcuts with a recorder control.</summary>
public sealed partial class ShortcutsPage : UserControl
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    private static readonly Dictionary<string, (string Title, string Description)> Info = new()
    {
        [ShortcutBinding.QuickNote] = ("Nota rápida",
            "Abre a nota rápida com o texto selecionado no app em uso (ou o que estiver na área de transferência) e salva nas notas de hoje."),
        [ShortcutBinding.ToggleWindow] = ("Mostrar/ocultar janela", "Mostra ou esconde a janela flutuante."),
    };

    private readonly App _app;
    private readonly List<Action> _refreshers = [];

    public ShortcutsPage(App app)
    {
        _app = app;
        var root = new StackPanel { Spacing = 12 };
        root.Children.Add(AccountsWindow.Note("Atalhos globais funcionam com qualquer app em primeiro plano. Clique na combinação e pressione as novas teclas."));
        foreach (var s in _app.Settings.Shortcuts) root.Children.Add(Card(s.Id));
        Content = root;
        // subscribed only while shown, so a closed settings window is not kept alive by the app
        Loaded += (_, _) =>
        {
            _app.ShortcutStatusChanged += OnShortcutStatusChanged;
            RefreshAll();
        };
        Unloaded += (_, _) => _app.ShortcutStatusChanged -= OnShortcutStatusChanged;
        RefreshAll();
    }

    private void OnShortcutStatusChanged() => DispatcherQueue?.TryEnqueue(RefreshAll);

    private ShortcutBinding Binding(string id) => _app.Settings.Shortcuts.First(s => s.Id == id);

    private void RefreshAll()
    {
        foreach (var r in _refreshers) r();
    }

    private Border Card(string id)
    {
        var (title, description) = Info.TryGetValue(id, out var i) ? i : (id, "");
        var panel = new StackPanel { Spacing = 12 };

        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(Theme.Text(title, "BodyStrongTextStyle"));
        var desc = Theme.Text(description, "CaptionTextStyle");
        desc.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(desc);
        head.Children.Add(text);
        var enabled = new ToggleSwitch { OnContent = "Ativo", OffContent = "Desativado", MinWidth = 0, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(enabled, 1);
        head.Children.Add(enabled);
        panel.Children.Add(head);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var recorder = new Button { Style = Theme.Style("SecondaryButtonStyle"), MinWidth = 190, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(recorder, "Gravar atalho: " + title);
        ToolTipService.SetToolTip(recorder, "Clique e pressione a nova combinação (Esc cancela)");
        row.Children.Add(recorder);
        var reset = new Button { Content = "Restaurar padrão", Style = Theme.Style("SubtleButtonStyle"), Padding = new Thickness(10, 6, 10, 6) };
        row.Children.Add(reset);
        panel.Children.Add(row);

        var status = Theme.Text("", "CaptionTextStyle");
        status.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(status);

        var recording = false;
        var loading = false;

        void Refresh()
        {
            var b = Binding(id);
            loading = true;
            enabled.IsOn = b.Enabled;
            loading = false;
            if (!recording) recorder.Content = b.IsSet ? Shortcuts.Format(b.Modifiers, b.Key) : "Definir atalho…";
            recorder.IsEnabled = b.Enabled;
            if (!b.Enabled) Status(status, "Desativado.", Theme.TextTertiary);
            else if (!b.IsSet) Status(status, "Sem atalho definido.", Theme.TextTertiary);
            else if (_app.ShortcutStatus.TryGetValue(id, out var ok) && ok) Status(status, "✓ Ativo em todo o Windows.", Theme.Success);
            else if (_app.ShortcutStatus.TryGetValue(id, out var ok2) && !ok2)
                Status(status, "⚠ Não foi possível registrar: a combinação está em uso pelo Windows ou por outro app. Escolha outra.", Theme.Warning);
            else Status(status, "", Theme.TextTertiary);
        }
        _refreshers.Add(Refresh);

        void StopRecording(bool apply)
        {
            if (!recording) return;
            recording = false;
            if (!apply) _app.ApplyShortcuts();
            Refresh();
        }

        recorder.Click += (_, _) =>
        {
            if (recording) return;
            recording = true;
            _app.SuspendShortcuts(); // so the current combination can be pressed again
            recorder.Content = "Pressione a combinação…";
            Status(status, "Pressione as teclas (ex.: Ctrl + Alt + N). Esc cancela.", Theme.TextSecondary);
            recorder.Focus(FocusState.Programmatic);
        };
        recorder.LostFocus += (_, _) => StopRecording(false);
        recorder.PreviewKeyDown += (_, e) =>
        {
            if (!recording) return;
            e.Handled = true;
            var vk = (int)e.Key;
            if (e.Key == VirtualKey.Escape)
            {
                StopRecording(false);
                return;
            }
            if (Shortcuts.IsModifierKey(vk)) return; // wait for the main key
            var mods = CurrentModifiers();
            if (Shortcuts.Validate(mods, vk) is { } error)
            {
                Status(status, error, Theme.Warning);
                return;
            }
            var b = Binding(id);
            b.Modifiers = mods;
            b.Key = vk;
            b.Enabled = true;
            recording = false;
            _app.ShortcutsChanged();
        };
        enabled.Toggled += (_, _) =>
        {
            if (loading) return;
            Binding(id).Enabled = enabled.IsOn;
            _app.ShortcutsChanged();
        };
        reset.Click += (_, _) =>
        {
            var d = Shortcuts.Default(id);
            var b = Binding(id);
            b.Modifiers = d.Modifiers;
            b.Key = d.Key;
            b.Enabled = d.Enabled;
            recording = false;
            _app.ShortcutsChanged();
        };
        return Theme.Card(panel, new Thickness(16, 14, 16, 14));
    }

    private static void Status(TextBlock t, string text, Microsoft.UI.Xaml.Media.Brush brush)
    {
        t.Text = text;
        t.Foreground = brush;
        t.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static HotkeyModifiers CurrentModifiers()
    {
        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        var m = HotkeyModifiers.None;
        if (Down(0x11)) m |= HotkeyModifiers.Ctrl;
        if (Down(0x12)) m |= HotkeyModifiers.Alt;
        if (Down(0x10)) m |= HotkeyModifiers.Shift;
        if (Down(0x5B) || Down(0x5C)) m |= HotkeyModifiers.Win;
        return m;
    }
}
