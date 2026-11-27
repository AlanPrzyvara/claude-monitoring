namespace ClaudeMonitoring.Core.Auth;

/// <summary>Supplies valid access tokens for browser-login accounts, refreshing them when needed.</summary>
public sealed class BrowserTokenProvider(TokenStore store, OAuthClient oauth)
{
    public static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public TokenStore Store => store;

    /// <summary>Returns a usable access token or null when the login is gone/expired.</summary>
    public async Task<string?> GetAccessTokenAsync(string tokenId, bool forceRefresh, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var tokens = store.Load(tokenId);
            if (tokens is null) return null;
            var now = DateTimeOffset.UtcNow;
            var needsRefresh = forceRefresh || tokens.ExpiresAt - now < RefreshMargin;
            if (!needsRefresh) return tokens.AccessToken;
            if (string.IsNullOrEmpty(tokens.RefreshToken))
            {
                return tokens.ExpiresAt > now && !forceRefresh ? tokens.AccessToken : null;
            }
            try
            {
                var refreshed = await oauth.RefreshAsync(tokens.RefreshToken, ct).ConfigureAwait(false);
                store.Save(tokenId, refreshed);
                return refreshed.AccessToken;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Error("token refresh failed", ex);
                // keep using the current token while it is still valid (network hiccup)
                return tokens.ExpiresAt > now && !forceRefresh ? tokens.AccessToken : null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
