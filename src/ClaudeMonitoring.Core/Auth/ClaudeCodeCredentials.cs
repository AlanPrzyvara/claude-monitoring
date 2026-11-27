using System.Text.Json;

namespace ClaudeMonitoring.Core.Auth;

public enum CredentialStatus
{
    Ok,
    Missing,
    Expired,
    Invalid,
}

public sealed record CredentialReadResult(CredentialStatus Status, string? AccessToken = null, DateTimeOffset? ExpiresAt = null);

/// <summary>
/// Reads the Claude Code OAuth credential (&lt;configDir&gt;\.credentials.json). Read-only:
/// this token is never refreshed by the app because refresh tokens rotate and doing so would log Claude Code out.
/// </summary>
public static class ClaudeCodeCredentials
{
    public const string FileName = ".credentials.json";

    public static CredentialReadResult Read(string configDir, DateTimeOffset now)
    {
        var path = Path.Combine(configDir, FileName);
        string json;
        try
        {
            if (!File.Exists(path)) return new CredentialReadResult(CredentialStatus.Missing);
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            json = reader.ReadToEnd();
        }
        catch
        {
            return new CredentialReadResult(CredentialStatus.Missing);
        }
        return Parse(json, now);
    }

    public static CredentialReadResult Parse(string json, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth) || oauth.ValueKind != JsonValueKind.Object)
            {
                return new CredentialReadResult(CredentialStatus.Missing);
            }
            var token = oauth.TryGetProperty("accessToken", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (string.IsNullOrEmpty(token)) return new CredentialReadResult(CredentialStatus.Missing);
            DateTimeOffset? expires = null;
            if (oauth.TryGetProperty("expiresAt", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var ms))
            {
                expires = DateTimeOffset.FromUnixTimeMilliseconds(ms);
            }
            if (expires is { } exp && exp <= now)
            {
                return new CredentialReadResult(CredentialStatus.Expired, token, exp);
            }
            return new CredentialReadResult(CredentialStatus.Ok, token, expires);
        }
        catch (JsonException)
        {
            return new CredentialReadResult(CredentialStatus.Invalid);
        }
    }
}
