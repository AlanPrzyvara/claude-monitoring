using System.Diagnostics;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Storage;

namespace ClaudeMonitoring.App;

/// <summary>Daily database backup, manual backup and restore (applied at the next start, see BackupStore).</summary>
public partial class App
{
    private Timer? _backupTimer;
    private string? _restoreMessage;
    private readonly SemaphoreSlim _backupGate = new(1, 1);

    public BackupStore Backups { get; } = new(AppPaths.DataDir);

    /// <summary>Raised (any thread) after a backup was created or removed.</summary>
    public event Action? BackupsChanged;

    /// <summary>Runs before the database is opened: swaps in a backup the user chose to restore.</summary>
    private void ApplyPendingRestore()
    {
        try
        {
            _restoreMessage = Backups.ApplyPendingRestore(DateTime.Now);
        }
        catch (Exception ex)
        {
            Log.Error("pending restore", ex);
        }
    }

    private void StartBackups()
    {
        if (_restoreMessage is { } msg)
        {
            _dispatcher?.TryEnqueue(() => ShowNotification("Restauração de backup", msg));
        }
        // first check shortly after start (not during it), then every hour
        _backupTimer = new Timer(_ => _ = AutoBackupAsync(), null, TimeSpan.FromMinutes(2), TimeSpan.FromHours(1));
    }

    private async Task AutoBackupAsync()
    {
        if (!Settings.Backup.Enabled || _db is null || _exiting) return;
        try
        {
            if (!Backups.AutoDue(DateTime.Now)) return;
            await CreateBackupAsync(BackupKind.Auto);
        }
        catch (Exception ex)
        {
            Log.Error("auto backup failed", ex);
        }
    }

    /// <summary>Creates a copy now (null when the database is unavailable or another copy is running).</summary>
    public async Task<BackupInfo?> CreateBackupAsync(BackupKind kind)
    {
        if (_db is not { } db) return null;
        if (!await _backupGate.WaitAsync(0)) return null;
        try
        {
            var info = await Task.Run(() =>
            {
                var b = Backups.Create(db, kind, DateTime.Now);
                Backups.Prune(Settings.Backup.Keep);
                return b;
            });
            Log.Info($"backup created ({info.KindLabel}, {Diagnostics.FormatSize(info.Size)})");
            return info;
        }
        finally
        {
            _backupGate.Release();
            BackupsChanged?.Invoke();
        }
    }

    public void PruneBackups()
    {
        Backups.Prune(Settings.Backup.Keep);
        BackupsChanged?.Invoke();
    }

    /// <summary>Marks the backup for restore and restarts the app (the swap happens before the database opens).</summary>
    public void RestoreAndRestart(BackupInfo backup)
    {
        Backups.ScheduleRestore(backup); // throws with a pt-BR message when the file is not usable
        Log.Info($"restore scheduled: {backup.FileName}");
        Restart();
    }

    /// <summary>Starts a new instance (which waits for this one to finish) and exits.</summary>
    public void Restart()
    {
        try
        {
            if (Environment.ProcessPath is { } exe)
            {
                Process.Start(new ProcessStartInfo(exe, Program.RestartedArg) { UseShellExecute = false });
            }
        }
        catch (Exception ex)
        {
            Log.Error("restart failed", ex);
        }
        // not from inside the confirmation's continuation: exiting while that window closes crashes WinUI
        _ = Task.Delay(400).ContinueWith(_ => _dispatcher?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ExitApp));
    }
}
