using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ClaudeMonitoring.Core.Usage;

public enum FetchStatus
{
    Ok,
    Unauthorized,
    RateLimited,
    Error,
}

public sealed record FetchResult(FetchStatus Status, UsageData? Data = null, string? Error = null, TimeSpan? RetryAfter = null);

/// <summary>HTTP client for GET https://api.anthropic.com/api/oauth/usage.</summary>
public sealed class UsageClient : IDisposable
{
    public const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
    public const string ProfileUrl = "https://api.anthropic.com/api/oauth/profile";
    public const string BetaHeader = "oauth-2025-04-20";

    private readonly HttpClient _http;

    public UsageClient(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(15);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("claude-monitoring/0.1");
    }

    public async Task<FetchResult> FetchAsync(string accessToken, CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(UsageUrl, accessToken);
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new FetchResult(FetchStatus.Unauthorized, Error: "401");
            }
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new FetchResult(FetchStatus.RateLimited, Error: "429", RetryAfter: resp.Headers.RetryAfter?.Delta);
            }
            if (!resp.IsSuccessStatusCode)
            {
                return new FetchResult(FetchStatus.Error, Error: $"HTTP {(int)resp.StatusCode}");
            }
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return new FetchResult(FetchStatus.Ok, UsageParser.Parse(body));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new FetchResult(FetchStatus.Error, Error: ex.GetType().Name);
        }
    }

    /// <summary>Best-effort profile lookup (response shape unverified): returns the first "email" found, or null.</summary>
    public async Task<string?> TryGetEmailAsync(string accessToken, CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(ProfileUrl, accessToken);
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            return FindString(doc.RootElement, "email");
        }
        catch
        {
            return null;
        }
    }

    internal static string? FindString(JsonElement el, string name)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in el.EnumerateObject())
                {
                    if (p.NameEquals(name) && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
                }
                foreach (var p in el.EnumerateObject())
                {
                    var found = FindString(p.Value, name);
                    if (found is not null) return found;
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in el.EnumerateArray())
                {
                    var found = FindString(item, name);
                    if (found is not null) return found;
                }
                break;
        }
        return null;
    }

    private static HttpRequestMessage CreateRequest(string url, string accessToken)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Add("anthropic-beta", BetaHeader);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return req;
    }

    public void Dispose() => _http.Dispose();
}
