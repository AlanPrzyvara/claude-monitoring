using System.Net;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Notes;
using ClaudeMonitoring.Core.Sheets;

namespace ClaudeMonitoring.App.Services;

/// <summary>
/// Runs the Google Sheets sync: ~2 s after a note changes, every 60 s, and on demand. Errors (offline, wrong URL)
/// back off exponentially up to 5 minutes; nothing is lost because the merge compares states again next time.
/// </summary>
public sealed class SheetsService : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PullInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    private readonly NotesStore _store;
    private readonly AppSettings _settings;
    private readonly SheetsSecretStore _secrets = new();
    // the script answers within ~30 s of work plus Google's overhead; leave room so a slow answer is not dropped
    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
    }) { Timeout = TimeSpan.FromSeconds(90) };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _timer;
    private SheetsSyncEngine? _engine;
    private SheetsSecretStore.Secret _secret;
    private int _failures;
    private bool _disposed;
    // a note changed while a sync was running: the running sync's finally must not wait the full PullInterval
    private volatile bool _dirty;
    // from the script's last "info" answer (sync or "Testar conexão"); null until one arrives
    private bool? _fastTagging;

    public SheetsService(NotesStore store, AppSettings settings)
    {
        _store = store;
        _settings = settings;
        _secret = _secrets.Load();
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ClaudeMonitoring/" + UpdateService.CurrentVersion);
        _timer = new Timer(_ => _ = SyncAsync(manual: false), null, Timeout.Infinite, Timeout.Infinite);
        _store.Changed += source =>
        {
            if (_engine is not null && ReferenceEquals(source, _engine)) return; // our own pulls
            _dirty = true;
            if (IsActive) Schedule(Debounce);
            else RefreshPending();
        };
        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
    }

    /// <summary>Back online: send what waited instead of finishing the backoff.</summary>
    private void OnNetworkChanged(object? sender, System.Net.NetworkInformation.NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable && Offline && IsActive) Schedule(TimeSpan.FromSeconds(3));
    }

    public SheetsSettings Options => _settings.Sheets;

    public string Url => _secret.Url;

    /// <summary>Token embedded in the script (generated on first use).</summary>
    public string Token
    {
        get
        {
            if (string.IsNullOrEmpty(_secret.Token)) SaveSecret(_secret.Url, SheetsSecretStore.NewToken());
            return _secret.Token;
        }
    }

    public bool IsConfigured => AppsScriptRemote.LooksLikeWebAppUrl(_secret.Url) && !string.IsNullOrEmpty(_secret.Token);

    public bool IsActive => Options.Enabled && IsConfigured;

    // ---------- status ----------

    public DateTimeOffset? LastSync { get; private set; }
    public string? LastError { get; private set; }
    public string? Warning { get; private set; }

    /// <summary>Work in progress that is not an error (big import in slices, script still busy).</summary>
    public string? Progress { get; private set; }
    public string? MostRecentTab { get; private set; }
    public int Pending { get; private set; }

    /// <summary>The last attempt could not reach Google; local changes wait (nothing is lost) and are sent later.</summary>
    public bool Offline { get; private set; }

    /// <summary>When the next automatic attempt runs (shown while offline).</summary>
    public DateTimeOffset? NextAttempt { get; private set; }
    public int ConflictsResolved { get; private set; }
    public bool Running { get; private set; }
    public SheetsSyncResult? LastResult { get; private set; }

    /// <summary>Raised (any thread) when the status changes.</summary>
    public event Action? StatusChanged;

    // ---------- configuration ----------

    public void SaveSecret(string url, string token)
    {
        var changedUrl = !string.Equals(url.Trim(), _secret.Url, StringComparison.Ordinal) && _secret.Url.Length > 0;
        _secret = new SheetsSecretStore.Secret(url.Trim(), token);
        try
        {
            _secrets.Save(_secret);
        }
        catch (Exception ex)
        {
            Log.Error("sheets secret save failed", ex);
        }
        if (changedUrl) _store.Database.ClearSheetSync(); // another spreadsheet: links no longer apply
        _engine = null;
    }

    public string NewToken()
    {
        SaveSecret(_secret.Url, SheetsSecretStore.NewToken());
        return _secret.Token;
    }

    public string ScriptSource() => AppsScriptSource.WithToken(Token);

    private ISheetsRemote Remote() => new FastTaggingProbe(new AppsScriptRemote(_secret.Url, _secret.Token, _http), this);

    /// <summary>Remembers <see cref="SheetsInfo.FastTagging"/> from the "info" call the sync already makes.</summary>
    private sealed class FastTaggingProbe(ISheetsRemote inner, SheetsService owner) : ISheetsRemote
    {
        public async Task<SheetsInfo> InfoAsync(bool light, CancellationToken ct)
        {
            var info = await inner.InfoAsync(light, ct);
            owner._fastTagging = info.FastTagging;
            return info;
        }

        public Task<SheetsList> ListAsync(IReadOnlyList<string> tabs, string? target, CancellationToken ct) => inner.ListAsync(tabs, target, ct);

        public Task<SheetsApplied> ApplyAsync(IReadOnlyList<SheetOp> ops, CancellationToken ct) => inner.ApplyAsync(ops, ct);
    }

    private SheetsSyncEngine Engine() => _engine ??= new SheetsSyncEngine(_store, Remote(), () => Options);

    /// <summary>"Testar conexão": tabs, most recent tab and header check.</summary>
    public async Task<string> TestAsync(string url)
    {
        if (!AppsScriptRemote.LooksLikeWebAppUrl(url)) return "A URL deve ser a do App da Web (https://script.google.com/macros/s/…/exec).";
        try
        {
            var info = await new AppsScriptRemote(url.Trim(), Token, _http).InfoAsync(light: false, CancellationToken.None);
            _fastTagging = info.FastTagging;
            var pattern = new TabNamePattern(Options.TabPattern);
            var (scope, recent) = pattern.Select(info.Tabs, Options.Start);
            var monthTabs = info.Tabs.Where(t => pattern.Parse(t.Name) is not null).ToList();
            var lines = new List<string>
            {
                $"✓ Conectado à planilha \"{info.Title}\" — {info.Tabs.Count} aba(s), {monthTabs.Count} no padrão {pattern.Pattern}.",
                recent is null ? "Nenhuma aba encontrada." : $"Aba mais recente: {recent.Name}" + (recent.HeaderOk ? " (cabeçalho OK)" : " — cabeçalho não reconhecido (esperado: Data, Colaborador, Projeto, …, Tempo gasto)"),
                scope.Count == 0
                    ? $"Nenhuma aba a partir de {pattern.Format(Options.Start.Year, Options.Start.Month)} ainda — crie-a para começar a sincronizar."
                    : $"Sincroniza: {string.Join(", ", scope.Select(t => t.Name))}.",
            };
            if (recent is not null && !string.IsNullOrEmpty(recent.DefaultProject)) lines.Add($"Projeto padrão: {recent.DefaultProject}");
            lines.Add(info.FastTagging ? "Importação rápida: ativada" : "Importação rápida: não ativada (opcional, veja a dica acima)");
            return string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            Log.Error("sheets test failed", ex);
            return "✗ " + ex.Message;
        }
    }

    // ---------- scheduling ----------

    public void Start()
    {
        if (IsActive) Schedule(TimeSpan.FromSeconds(5));
        RefreshPending();
    }

    /// <summary>Re-evaluates after settings changed (enable/disable, URL, start date, pattern).</summary>
    public void SettingsChanged()
    {
        _engine = null;
        if (IsActive) Schedule(TimeSpan.FromSeconds(1));
        else _timer.Change(Timeout.Infinite, Timeout.Infinite);
        RefreshPending();
    }

    private void Schedule(TimeSpan due)
    {
        if (_disposed) return;
        try
        {
            _timer.Change(due, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // exiting
        }
    }

    private void RefreshPending()
    {
        try
        {
            Pending = IsConfigured ? Engine().CountPending() : 0;
        }
        catch (Exception ex)
        {
            Log.Error("sheets pending count failed", ex);
        }
        StatusChanged?.Invoke();
    }

    public async Task SyncAsync(bool manual)
    {
        if (!IsActive && !(manual && IsConfigured)) return;
        if (!await _gate.WaitAsync(0))
        {
            if (manual) Schedule(TimeSpan.FromSeconds(2));
            return;
        }
        _dirty = false; // this sync picks up every change made so far
        Running = true;
        StatusChanged?.Invoke();
        var next = PullInterval;
        try
        {
            var result = await Engine().SyncAsync();
            Progress = null;
            LastResult = result;
            LastSync = DateTimeOffset.Now;
            LastError = null;
            Offline = false;
            Warning = result.Warning;
            MostRecentTab = result.MostRecentTab;
            ConflictsResolved += result.Conflicts;
            _failures = 0;
            if (result.Changes > 0) Log.Info($"sheets sync: +{result.CreatedRemote} remote, +{result.CreatedLocal} local, ↑{result.Pushed} ↓{result.Pulled}, -{result.DeletedRemote}/-{result.DeletedLocal}");
            if (result.More)
            {
                // big import: the script works in ~30 s slices; continue right away
                Progress = _fastTagging == false
                    ? "Importando aos poucos… Para acelerar, ative a importação rápida: veja Configurações › Sheets"
                    : "Importando a planilha aos poucos…";
                next = TimeSpan.FromSeconds(2);
            }
        }
        catch (SheetsBusyException)
        {
            // the previous call is still running in Google (it holds the lock): not an error, just wait
            LastError = null;
            Progress = "Planilha ocupada com a sincronização anterior — tentando de novo…";
            next = TimeSpan.FromSeconds(20);
        }
        catch (SheetsOfflineException ex)
        {
            // no network / Google unreachable: not an error for the user, the changes are queued locally
            _failures++;
            Offline = true;
            LastError = null;
            Progress = null;
            if (_failures == 1) Log.Info("sheets offline: " + ex.Message);
            next = TimeSpan.FromSeconds(Math.Min(120, 15 * _failures));
        }
        catch (Exception ex)
        {
            _failures++;
            Offline = false;
            LastError = ex is SheetsRemoteException ? ex.Message : "Falha na sincronização: " + ex.Message;
            Log.Error("sheets sync failed", ex);
            next = TimeSpan.FromSeconds(Math.Min(MaxBackoff.TotalSeconds, 5 * Math.Pow(2, _failures)));
        }
        finally
        {
            Running = false;
            _gate.Release();
            try
            {
                Pending = Engine().CountPending();
            }
            catch
            {
                // keep the previous count
            }
            if (_dirty && next > Debounce) next = Debounce;
            NextAttempt = IsActive ? DateTimeOffset.Now + next : null;
            StatusChanged?.Invoke();
            if (IsActive) Schedule(next);
        }
    }

    /// <summary>Short pt-BR status for indicators: (text, kind) with kind "ok" | "pending" | "offline" | "error" | "off".</summary>
    public (string Text, string Kind) Summary()
    {
        if (!IsActive) return ("Google Sheets desativado", "off");
        if (Running) return (Progress ?? "Sincronizando…", "pending");
        if (Progress is not null) return (Progress, "pending");
        if (Offline)
        {
            return (Pending > 0 ? $"Sem conexão · {Pending} {(Pending == 1 ? "alteração aguardando" : "alterações aguardando")} envio" : "Sem conexão com o Google", "offline");
        }
        if (LastError is not null) return ("Erro na sincronização", "error");
        if (Warning is not null) return (Warning, "error");
        if (Pending > 0) return ($"{Pending} {(Pending == 1 ? "alteração aguardando" : "alterações aguardando")} envio", "pending");
        return (LastSync is { } t ? $"Sincronizado às {t:HH:mm}" : "Aguardando sincronização", "ok");
    }

    public void Dispose()
    {
        _disposed = true;
        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        _timer.Dispose();
        _http.Dispose();
    }
}
