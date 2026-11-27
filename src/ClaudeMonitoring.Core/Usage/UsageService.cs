using System.Collections.Concurrent;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Auth;

namespace ClaudeMonitoring.Core.Usage;

/// <summary>
/// Polls the usage endpoint for every configured account (once at start and every 150 s).
/// Only one refresh runs at a time; concurrent requests share the in-flight task.
/// Events are raised on a background thread.
/// </summary>
public sealed class UsageService : IAsyncDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(150);
    private static readonly TimeSpan MinBackoff = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(30);

    public const string MsgOpenClaudeCode = "abra o Claude Code nessa conta";
    public const string MsgBrowserLogin = "entre pelo navegador novamente";

    private readonly Func<IReadOnlyList<AccountConfig>> _accounts;
    private readonly UsageClient _client;
    private readonly BrowserTokenProvider _browserTokens;
    private readonly ConcurrentDictionary<string, AccountState> _states = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, TimeSpan Last)> _backoff = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private Task? _inflight;
    private Task? _loop;

    public UsageService(Func<IReadOnlyList<AccountConfig>> accounts, UsageClient client, BrowserTokenProvider browserTokens)
    {
        _accounts = accounts;
        _client = client;
        _browserTokens = browserTokens;
    }

    /// <summary>Raised whenever an account's state changes (accountId, state).</summary>
    public event Action<string, AccountState>? StateChanged;

    /// <summary>Raised after a refresh cycle finishes.</summary>
    public event Action? RefreshCompleted;

    /// <summary>Raised for each successful fresh fetch (account, data).</summary>
    public event Action<AccountConfig, UsageData>? UsageFetched;

    public AccountState GetState(string accountId) => _states.TryGetValue(accountId, out var s) ? s : AccountState.Loading;

    public void Start()
    {
        _loop ??= Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            await RefreshAllAsync().ConfigureAwait(false);
            using var timer = new PeriodicTimer(PollInterval);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await RefreshAllAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Refreshes all accounts; joins the in-flight refresh if there is one.</summary>
    public Task RefreshAllAsync(bool ignoreBackoff = false)
    {
        lock (_gate)
        {
            if (_inflight is { IsCompleted: false }) return _inflight;
            _inflight = Task.Run(() => RefreshCoreAsync(ignoreBackoff, _cts.Token));
            return _inflight;
        }
    }

    /// <summary>Drops cached state for accounts that no longer exist (after settings change).</summary>
    public void Prune(IEnumerable<string> keepIds)
    {
        var keep = keepIds.ToHashSet();
        foreach (var id in _states.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _states.TryRemove(id, out _);
            _backoff.TryRemove(id, out _);
        }
    }

    private async Task RefreshCoreAsync(bool ignoreBackoff, CancellationToken ct)
    {
        try
        {
            var accounts = _accounts();
            await Task.WhenAll(accounts.Select(a => RefreshAccountAsync(a, ignoreBackoff, ct))).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Error("refresh failed", ex);
        }
        RefreshCompleted?.Invoke();
    }

    private async Task RefreshAccountAsync(AccountConfig account, bool ignoreBackoff, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (!ignoreBackoff && _backoff.TryGetValue(account.Id, out var b) && b.Until > now)
        {
            return; // rate limited: keep whatever we have
        }

        if (!_states.ContainsKey(account.Id)) SetState(account.Id, AccountState.Loading);

        FetchResult result;
        if (account.IsBrowser)
        {
            if (string.IsNullOrEmpty(account.TokenId))
            {
                SetState(account.Id, new AccountState(AccountStatus.LoginExpired, Message: MsgBrowserLogin));
                return;
            }
            var token = await _browserTokens.GetAccessTokenAsync(account.TokenId, false, ct).ConfigureAwait(false);
            if (token is null)
            {
                SetState(account.Id, new AccountState(AccountStatus.LoginExpired, Message: MsgBrowserLogin));
                return;
            }
            result = await _client.FetchAsync(token, ct).ConfigureAwait(false);
            if (result.Status == FetchStatus.Unauthorized)
            {
                token = await _browserTokens.GetAccessTokenAsync(account.TokenId, true, ct).ConfigureAwait(false);
                if (token is not null) result = await _client.FetchAsync(token, ct).ConfigureAwait(false);
            }
            if (result.Status == FetchStatus.Unauthorized)
            {
                SetState(account.Id, new AccountState(AccountStatus.LoginExpired, Message: MsgBrowserLogin));
                return;
            }
        }
        else
        {
            var cred = ClaudeCodeCredentials.Read(account.EffectiveConfigDir ?? AppPaths.DefaultClaudeConfigDir, now);
            if (cred.Status != CredentialStatus.Ok || cred.AccessToken is null)
            {
                SetState(account.Id, new AccountState(AccountStatus.LoginExpired, Message: MsgOpenClaudeCode));
                return;
            }
            result = await _client.FetchAsync(cred.AccessToken, ct).ConfigureAwait(false);
            if (result.Status == FetchStatus.Unauthorized)
            {
                // never refresh Claude Code's own token: it would rotate it and log Claude Code out
                SetState(account.Id, new AccountState(AccountStatus.LoginExpired, Message: MsgOpenClaudeCode));
                return;
            }
        }

        if (result.Status == FetchStatus.Ok && result.Data is not null)
        {
            _backoff.TryRemove(account.Id, out _);
            SetState(account.Id, new AccountState(AccountStatus.Ok, result.Data, Stale: false, UpdatedAt: DateTimeOffset.UtcNow));
            try
            {
                UsageFetched?.Invoke(account, result.Data);
            }
            catch (Exception ex)
            {
                Log.Error("UsageFetched handler failed", ex);
            }
            return;
        }

        if (result.Status == FetchStatus.RateLimited)
        {
            var last = _backoff.TryGetValue(account.Id, out var prev) ? prev.Last : TimeSpan.Zero;
            var next = result.RetryAfter is { } ra && ra > TimeSpan.Zero
                ? ra
                : last == TimeSpan.Zero ? MinBackoff : TimeSpan.FromTicks(Math.Min(last.Ticks * 2, MaxBackoff.Ticks));
            _backoff[account.Id] = (DateTimeOffset.UtcNow + next, next);
        }

        var previous = GetState(account.Id);
        if (previous.Usage is not null)
        {
            SetState(account.Id, previous with { Status = AccountStatus.Ok, Stale = true, Message = "sem conexão" });
        }
        else
        {
            SetState(account.Id, new AccountState(AccountStatus.Unavailable, Message: result.Status == FetchStatus.RateLimited
                ? "limite de requisições, tentando mais tarde"
                : "sem conexão"));
        }
    }

    private void SetState(string accountId, AccountState state)
    {
        _states[accountId] = state;
        try
        {
            StateChanged?.Invoke(accountId, state);
        }
        catch (Exception ex)
        {
            Log.Error("StateChanged handler failed", ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            if (_loop is not null) await _loop.ConfigureAwait(false);
            if (_inflight is not null) await _inflight.ConfigureAwait(false);
        }
        catch
        {
            // shutting down
        }
        _cts.Dispose();
    }
}
