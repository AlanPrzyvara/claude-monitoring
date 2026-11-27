using System.Net;
using ClaudeMonitoring.Core;
using Velopack;
using Velopack.Sources;

namespace ClaudeMonitoring.App.Services;

/// <summary>
/// Auto-update from GitHub releases (Velopack). Only active when installed by the Setup (not for dist/dev
/// builds). Checks ~30 s after start and every 6 h; downloads in the background and asks to restart.
/// Failures (offline, private repository → 404) are logged only.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string RepoUrl = "https://github.com/AlanPrzyvara/claude-monitoring";
    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private readonly UpdateManager? _mgr;
    private readonly CancellationTokenSource _cts = new();
    private UpdateInfo? _ready;
    private bool _busy;

    public UpdateService()
    {
        try
        {
            _mgr = new UpdateManager(new GithubSource(RepoUrl, accessToken: null, prerelease: false));
        }
        catch (Exception ex)
        {
            Log.Error("update manager init failed", ex);
        }
    }

    /// <summary>App version (from the assembly; matches the Velopack package version when installed).</summary>
    public static string CurrentVersion =>
        typeof(UpdateService).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public bool IsInstalled => _mgr?.IsInstalled == true;

    /// <summary>Version ready to install (downloaded), if any.</summary>
    public string? ReadyVersion => _ready?.TargetFullRelease.Version.ToString();

    public string Status { get; private set; } = "";

    /// <summary>Raised (on a background thread) when <see cref="Status"/> / <see cref="ReadyVersion"/> change.</summary>
    public event Action? Changed;

    public void Start()
    {
        if (!IsInstalled)
        {
            Status = "Atualizações automáticas só funcionam na versão instalada pelo instalador.";
            return;
        }
        _ = LoopAsync(_cts.Token);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(FirstCheck, ct);
            while (!ct.IsCancellationRequested)
            {
                await CheckAsync(manual: false);
                await Task.Delay(Interval, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // exiting
        }
    }

    /// <summary>Checks, and downloads when there is a new version. Returns a friendly pt-BR status.</summary>
    public async Task<string> CheckAsync(bool manual)
    {
        if (_mgr is null || !IsInstalled)
        {
            return SetStatus("Atualizações automáticas só funcionam na versão instalada pelo instalador.");
        }
        if (_ready is not null) return SetStatus($"Versão {ReadyVersion} pronta — reinicie para atualizar.");
        if (_busy) return Status;
        _busy = true;
        try
        {
            if (manual) SetStatus("Verificando…");
            var info = await _mgr.CheckForUpdatesAsync();
            if (info is null) return SetStatus($"Você está na versão mais recente ({CurrentVersion}). Verificado às {DateTime.Now:HH:mm}.");
            SetStatus($"Baixando a versão {info.TargetFullRelease.Version}…");
            await _mgr.DownloadUpdatesAsync(info);
            _ready = info;
            Log.Info($"update {info.TargetFullRelease.Version} downloaded");
            return SetStatus($"Versão {ReadyVersion} pronta — reinicie para atualizar.");
        }
        catch (Exception ex)
        {
            Log.Error("update check failed", ex);
            var notFound = ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound } || ex.Message.Contains("404");
            return SetStatus(notFound
                ? "Não foi possível verificar — o repositório pode estar privado (as atualizações funcionam quando ele for público)."
                : "Não foi possível verificar agora (sem internet?). Tente mais tarde.");
        }
        finally
        {
            _busy = false;
        }
    }

    private string SetStatus(string status)
    {
        Status = status;
        Changed?.Invoke();
        return status;
    }

    /// <summary>Installs the downloaded update and restarts the app.</summary>
    public void ApplyAndRestart()
    {
        if (_mgr is null || _ready is null) return;
        try
        {
            _mgr.ApplyUpdatesAndRestart(_ready);
        }
        catch (Exception ex)
        {
            Log.Error("apply update failed", ex);
        }
    }

    /// <summary>On exit: if an update is ready, install it after the app closes (no restart).</summary>
    public void ApplyOnExit()
    {
        if (_mgr is null || _ready is null) return;
        try
        {
            _mgr.WaitExitThenApplyUpdates(_ready, silent: true, restart: false);
        }
        catch (Exception ex)
        {
            Log.Error("apply update on exit failed", ex);
        }
    }

    public void Dispose() => _cts.Cancel();
}
