using System.Net;
using System.Text;

namespace ClaudeMonitoring.App.Services;

/// <summary>
/// Development aid (CLAUDE_MONITORING_DEMO=1): answers usage requests locally with sample numbers so the UI
/// can be exercised without network access or real credentials.
/// </summary>
internal sealed class DemoUsageHandler : HttpMessageHandler
{
    public static bool Enabled => Environment.GetEnvironmentVariable("CLAUDE_MONITORING_DEMO") == "1";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = request.Headers.Authorization?.Parameter ?? "";
        var seed = token.Sum(c => (int)c) % 60; // stable per token, unlike string.GetHashCode
        var now = DateTimeOffset.UtcNow;
        var json = $$$"""
            {"five_hour":{"utilization":{{{20 + seed}}}.4,"resets_at":"{{{now.AddMinutes(160):yyyy-MM-ddTHH:mm:ss.ffffffzzz}}}"},
             "seven_day":{"utilization":{{{10 + seed / 2}}},"resets_at":"{{{now.AddDays(3):yyyy-MM-ddTHH:mm:ssZ}}}"}}
            """;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
    }
}
