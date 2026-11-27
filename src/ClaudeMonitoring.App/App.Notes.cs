using ClaudeMonitoring.App.Views;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Storage;
using Microsoft.UI.Xaml;

namespace ClaudeMonitoring.App;

public partial class App
{
    private NotesView? _notesView;

    private partial UIElement? CreateNotesView(Database db)
    {
        try
        {
            _notesView = new NotesView(new NotesStore(db));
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
