using ClaudeMonitoring.App.Views;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Storage;
using Microsoft.UI.Xaml;

namespace ClaudeMonitoring.App;

public partial class App
{
    private NotesView? _notesView;

    /// <summary>Shared notes store (checklist, quick note, spreadsheet).</summary>
    public NotesStore? NotesStore { get; private set; }

    private partial UIElement? CreateNotesView(Database db)
    {
        try
        {
            NotesStore = new NotesStore(db);
            _notesView = new NotesView(NotesStore);
            return _notesView;
        }
        catch (Exception ex)
        {
            Log.Error("notes init failed", ex);
            return null;
        }
    }

    /// <summary>Saves pending note edits before the database closes.</summary>
    public void FlushNotes() => _notesView?.Flush();
}
