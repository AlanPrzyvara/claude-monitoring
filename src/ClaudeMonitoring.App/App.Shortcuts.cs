using ClaudeMonitoring.App.Interop;
using ClaudeMonitoring.App.Views;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Accounts;

namespace ClaudeMonitoring.App;

/// <summary>Global shortcuts: quick note (default Win+J) and show/hide window.</summary>
public partial class App
{
    private HotkeyManager? _hotkeys;
    private QuickNoteWindow? _quickNote;
    private bool _capturing;

    /// <summary>Raised after shortcuts are (re)registered, so the settings page can show the status.</summary>
    public event Action? ShortcutStatusChanged;

    /// <summary>true = registered, false = failed; missing = disabled / not set.</summary>
    public IReadOnlyDictionary<string, bool> ShortcutStatus => _hotkeys?.Status ?? new Dictionary<string, bool>();

    private void StartShortcuts()
    {
        if (_window is null) return;
        try
        {
            _hotkeys = new HotkeyManager(_window.Hwnd);
            _hotkeys.Pressed += OnShortcut;
            var failed = ApplyShortcuts();
            foreach (var id in failed)
            {
                var s = Settings.Shortcuts.First(x => x.Id == id);
                ShowNotification("Atalho indisponível",
                    $"{Shortcuts.Format(s.Modifiers, s.Key)} já está em uso pelo Windows ou por outro app. Escolha outra combinação em Configurações › Atalhos.");
            }
        }
        catch (Exception ex)
        {
            Log.Error("shortcuts init failed", ex);
        }
    }

    /// <summary>Re-registers all shortcuts from settings. Returns the ids that could not be registered.</summary>
    public List<string> ApplyShortcuts()
    {
        if (_hotkeys is null) return [];
        var failed = _hotkeys.Apply(Settings.Shortcuts);
        ShortcutStatusChanged?.Invoke();
        return failed;
    }

    /// <summary>Temporarily releases all shortcuts (while recording a new combination).</summary>
    public void SuspendShortcuts() => _hotkeys?.UnregisterAll();

    /// <summary>Called by the settings page after a shortcut changed.</summary>
    public void ShortcutsChanged()
    {
        Settings.Shortcuts = Shortcuts.Normalize(Settings.Shortcuts);
        SaveSettings();
        ApplyShortcuts();
    }

    private void OnShortcut(string id)
    {
        switch (id)
        {
            case ShortcutBinding.QuickNote:
                _ = QuickNoteAsync();
                break;
            case ShortcutBinding.ToggleWindow:
                _window?.ToggleWindow();
                break;
        }
    }

    private async Task QuickNoteAsync()
    {
        if (_quickNote is not null)
        {
            _quickNote.BringToFront();
            return;
        }
        if (_capturing || _window is null) return;
        if (NotesStore is null)
        {
            ShowNotification("Nota rápida", "As notas não estão disponíveis (banco de dados) — veja app.log.");
            return;
        }
        _capturing = true;
        try
        {
            var capture = await SelectionCapture.CaptureAsync(_window.Hwnd);
            _quickNote = new QuickNoteWindow(NotesStore, capture.Text, capture.FromSelection);
            _quickNote.Closed += (_, _) => _quickNote = null;
            _quickNote.Saved += () => ShowNotification("Nota salva", "Adicionada às notas de hoje.");
            _quickNote.BringToFront();
        }
        catch (Exception ex)
        {
            Log.Error("quick note failed", ex);
        }
        finally
        {
            _capturing = false;
        }
    }

    private void StopShortcuts()
    {
        _hotkeys?.Dispose();
        _hotkeys = null;
    }
}
