using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClaudeMonitoring.Core.Auth;

public sealed record OAuthTokens(
    [property: JsonPropertyName("accessToken")] string AccessToken,
    [property: JsonPropertyName("refreshToken")] string? RefreshToken,
    [property: JsonPropertyName("expiresAt")] DateTimeOffset ExpiresAt,
    [property: JsonPropertyName("scope")] string? Scope);

public sealed class OAuthException(string message) : Exception(message);

/// <summary>A prepared authorization request (PKCE verifier + state + URL).</summary>
public sealed record AuthorizationRequest(Uri Url, string RedirectUri, string Verifier, string State);

/// <summary>
/// Unofficial "sign in with the browser" flow (OAuth 2.0 authorization code + PKCE, public client).
/// May stop working at any time if the endpoints change.
/// </summary>
public sealed class OAuthClient : IDisposable
{
    public const string ClientId = "9d1c250a-e61b-44d9-88ed-5944d1962f5e";
    public const string AuthorizeUrl = "https://claude.com/cai/oauth/authorize";
    public const string TokenUrl = "https://platform.claude.com/v1/oauth/token";
    public const string ManualRedirectUri = "https://platform.claude.com/oauth/code/callback";
    public const string SuccessUrl = "https://platform.claude.com/oauth/code/success?app=claude-code";
    public const string Scopes = "user:profile user:inference user:sessions:claude_code user:mcp_servers user:file_upload user:plugins";
    public static readonly TimeSpan LoginTimeout = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;

    public OAuthClient(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("claude-monitoring/0.1");
    }

    public static AuthorizationRequest CreateAuthorizationRequest(string redirectUri, string? verifier = null, string? state = null)
    {
        verifier ??= Pkce.CreateVerifier();
        state ??= Pkce.CreateState();
        var query = new StringBuilder();
        void Add(string k, string v)
        {
            query.Append(query.Length == 0 ? '?' : '&').Append(k).Append('=').Append(Uri.EscapeDataString(v));
        }
        Add("code", "true");
        Add("client_id", ClientId);
        Add("response_type", "code");
        Add("redirect_uri", redirectUri);
        Add("scope", Scopes);
        Add("code_challenge", Pkce.Challenge(verifier));
        Add("code_challenge_method", "S256");
        Add("state", state);
        return new AuthorizationRequest(new Uri(AuthorizeUrl + query), redirectUri, verifier, state);
    }

    /// <summary>
    /// Full loopback flow: listens on localhost:&lt;free port&gt;/callback, opens the browser and
    /// exchanges the authorization code.
    /// </summary>
    public async Task<OAuthTokens> LoginWithBrowserAsync(Action<Uri> openBrowser, CancellationToken ct)
    {
        var port = GetFreePort();
        var redirect = $"http://localhost:{port}/callback";
        var request = CreateAuthorizationRequest(redirect);

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(LoginTimeout);
        await using var reg = timeout.Token.Register(() =>
        {
            try { listener.Stop(); } catch { /* ignore */ }
        });

        openBrowser(request.Url);

        while (true)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (timeout.IsCancellationRequested)
            {
                ct.ThrowIfCancellationRequested();
                throw new OAuthException("Tempo esgotado aguardando o login no navegador.");
            }

            if (!string.Equals(ctx.Request.Url?.AbsolutePath, "/callback", StringComparison.Ordinal))
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                continue;
            }

            var qs = ParseQuery(ctx.Request.Url!.Query);
            qs.TryGetValue("code", out var code);
            qs.TryGetValue("state", out var state);
            qs.TryGetValue("error", out var error);

            if (error is not null || string.IsNullOrEmpty(code))
            {
                await WriteHtmlAsync(ctx, "Falha no login", $"O login não foi concluído ({WebUtility.HtmlEncode(error ?? "sem código")}). Pode fechar esta aba.").ConfigureAwait(false);
                throw new OAuthException("Login cancelado ou recusado: " + (error ?? "sem código"));
            }
            if (!string.Equals(state, request.State, StringComparison.Ordinal))
            {
                await WriteHtmlAsync(ctx, "Falha no login", "Estado inválido. Tente novamente.").ConfigureAwait(false);
                throw new OAuthException("Parâmetro state inválido.");
            }

            try
            {
                var tokens = await ExchangeCodeAsync(code, state!, request, ct).ConfigureAwait(false);
                ctx.Response.StatusCode = 302;
                ctx.Response.RedirectLocation = SuccessUrl;
                ctx.Response.Close();
                return tokens;
            }
            catch (Exception ex)
            {
                await WriteHtmlAsync(ctx, "Falha no login", "Não foi possível trocar o código por um token. Pode fechar esta aba.").ConfigureAwait(false);
                throw ex as OAuthException ?? new OAuthException("Falha na troca do código: " + ex.Message);
            }
        }
    }

    /// <summary>Manual fallback: the user pastes "code#state" shown by the platform callback page.</summary>
    public Task<OAuthTokens> ExchangePastedCodeAsync(string pasted, AuthorizationRequest request, CancellationToken ct)
    {
        var (code, state) = SplitPastedCode(pasted);
        if (string.IsNullOrEmpty(code)) throw new OAuthException("Código vazio.");
        if (state is not null && !string.Equals(state, request.State, StringComparison.Ordinal))
        {
            throw new OAuthException("O código colado não corresponde a este login (state diferente).");
        }
        return ExchangeCodeAsync(code, state ?? request.State, request, ct);
    }

    public static (string Code, string? State) SplitPastedCode(string pasted)
    {
        var s = pasted.Trim();
        var idx = s.IndexOf('#');
        return idx < 0 ? (s, null) : (s[..idx], s[(idx + 1)..]);
    }

    public async Task<OAuthTokens> ExchangeCodeAsync(string code, string state, AuthorizationRequest request, CancellationToken ct)
    {
        var body = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = request.RedirectUri,
            ["client_id"] = ClientId,
            ["code_verifier"] = request.Verifier,
            ["state"] = state,
        };
        return await PostTokenAsync(body, previousRefresh: null, ct).ConfigureAwait(false);
    }

    public async Task<OAuthTokens> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var body = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = ClientId,
            ["scope"] = Scopes,
        };
        return await PostTokenAsync(body, refreshToken, ct).ConfigureAwait(false);
    }

    private async Task<OAuthTokens> PostTokenAsync(Dictionary<string, string> body, string? previousRefresh, CancellationToken ct)
    {
        using var resp = await _http.PostAsJsonAsync(TokenUrl, body, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new OAuthException($"Token endpoint HTTP {(int)resp.StatusCode}");
        }
        return ParseTokenResponse(text, DateTimeOffset.UtcNow, previousRefresh);
    }

    public static OAuthTokens ParseTokenResponse(string json, DateTimeOffset now, string? previousRefresh)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var access = root.TryGetProperty("access_token", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        if (string.IsNullOrEmpty(access)) throw new OAuthException("Resposta sem access_token.");
        var refresh = root.TryGetProperty("refresh_token", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
        var expiresIn = root.TryGetProperty("expires_in", out var e) && e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 3600;
        var scope = root.TryGetProperty("scope", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        return new OAuthTokens(access, string.IsNullOrEmpty(refresh) ? previousRefresh : refresh, now.AddSeconds(expiresIn), scope);
    }

    internal static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = part.IndexOf('=');
            var key = Uri.UnescapeDataString(idx < 0 ? part : part[..idx]);
            var value = idx < 0 ? "" : Uri.UnescapeDataString(part[(idx + 1)..].Replace('+', ' '));
            result[key] = value;
        }
        return result;
    }

    private static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static async Task WriteHtmlAsync(HttpListenerContext ctx, string title, string message)
    {
        try
        {
            var html = $"<!doctype html><html lang=\"pt-BR\"><meta charset=\"utf-8\"><title>{title}</title>" +
                       "<body style=\"font-family:Segoe UI,sans-serif;background:#1f1f24;color:#eee;display:flex;align-items:center;justify-content:center;height:100vh;margin:0\">" +
                       $"<div><h2>Claude Monitoring</h2><p>{message}</p></div></body></html>";
            var bytes = Encoding.UTF8.GetBytes(html);
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            ctx.Response.Close();
        }
        catch
        {
            // browser went away
        }
    }

    public void Dispose() => _http.Dispose();
}
