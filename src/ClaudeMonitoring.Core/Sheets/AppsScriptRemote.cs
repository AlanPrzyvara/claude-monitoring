using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClaudeMonitoring.Core.Sheets;

/// <summary>
/// <see cref="ISheetsRemote"/> over the Apps Script Web App: POST JSON {token, action, ...}. Google answers the
/// POST with a 302 to script.googleusercontent.com; HttpClient follows it as a GET (the result is cached there).
/// </summary>
public sealed class AppsScriptRemote(string url, string token, HttpClient http) : ISheetsRemote
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static bool LooksLikeWebAppUrl(string? u) =>
        Uri.TryCreate(u?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Equals("script.google.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.EndsWith("/exec", StringComparison.Ordinal);

    private async Task<JsonNode> CallAsync(object payload, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsJsonAsync(url, payload, Json, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new SheetsOfflineException("Sem conexão com o Google (" + ex.Message + ").", ex);
        }
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new SheetsRemoteException($"O Google respondeu {(int)response.StatusCode}. Confira a URL da implantação.");
        }
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            // an HTML page usually means a wrong URL or a deployment that is not "Anyone"
            throw new SheetsRemoteException("A URL não respondeu como o script do Claude Monitoring (confira a implantação: App da Web, acesso \"Qualquer pessoa\").");
        }
        if (node?["ok"]?.GetValue<bool>() != true)
        {
            var error = node?["error"]?.GetValue<string>() ?? "erro desconhecido";
            if (error == "busy" || error.Contains("bloqueio", StringComparison.OrdinalIgnoreCase) || error.Contains("lock timeout", StringComparison.OrdinalIgnoreCase))
            {
                throw new SheetsBusyException(); // older scripts report the lock timeout as an error message
            }
            throw new SheetsRemoteException(error == "unauthorized" ? "Token recusado: copie o script de novo e reimplante." : "Erro no script: " + error);
        }
        return node!;
    }

    public async Task<SheetsInfo> InfoAsync(bool light, CancellationToken ct)
    {
        var node = await CallAsync(new { token, action = "info", light }, ct);
        return node.Deserialize<SheetsInfo>(Json) ?? new SheetsInfo();
    }

    public async Task<SheetsList> ListAsync(IReadOnlyList<string> tabs, string? target, CancellationToken ct)
    {
        var node = await CallAsync(new { token, action = "list", tabs, target }, ct);
        return new SheetsList
        {
            Rows = node["rows"]?.Deserialize<List<SheetRow>>(Json) ?? [],
            More = More(node),
            Tabs = node["tabs"]?.Deserialize<List<SheetTab>>(Json),
            Target = node["target"]?.Deserialize<SheetTab>(Json),
        };
    }

    public async Task<SheetsApplied> ApplyAsync(IReadOnlyList<SheetOp> ops, CancellationToken ct)
    {
        var node = await CallAsync(new { token, action = "apply", ops }, ct);
        return new SheetsApplied { Results = node["results"]?.Deserialize<List<SheetOpResult>>(Json) ?? [], More = More(node) };
    }

    private static bool More(JsonNode node) => node["more"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}

/// <summary>The Apps Script source shipped with the app, with the shared token filled in.</summary>
public static class AppsScriptSource
{
    public const string TokenPlaceholder = "__CM_TOKEN__";

    public static string Template
    {
        get
        {
            using var s = typeof(AppsScriptSource).Assembly.GetManifestResourceStream("ClaudeMonitoring.Core.Sheets.Code.gs")
                          ?? throw new InvalidOperationException("Code.gs not embedded");
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
    }

    public static string WithToken(string token) => Template.Replace(TokenPlaceholder, token, StringComparison.Ordinal);
}
