using ClaudeMonitoring.Core.Auth;

namespace ClaudeMonitoring.Core.Tests;

public class PkceTests
{
    [Fact]
    public void ChallengeMatchesRfc7636Vector()
    {
        // RFC 7636 appendix B
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            Pkce.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Fact]
    public void VerifierIsUrlSafeAndUnique()
    {
        var a = Pkce.CreateVerifier();
        var b = Pkce.CreateVerifier();
        Assert.NotEqual(a, b);
        Assert.Equal(43, a.Length);
        Assert.DoesNotContain('=', a);
        Assert.DoesNotContain('+', a);
        Assert.DoesNotContain('/', a);
    }

    [Fact]
    public void AuthorizeUrlContainsPkceParameters()
    {
        var req = OAuthClient.CreateAuthorizationRequest("http://localhost:1234/callback", "verifier-123", "state-xyz");
        var q = OAuthClient_ParseQuery(req.Url.Query);
        Assert.StartsWith(OAuthClient.AuthorizeUrl, req.Url.ToString());
        Assert.Equal("true", q["code"]);
        Assert.Equal(OAuthClient.ClientId, q["client_id"]);
        Assert.Equal("code", q["response_type"]);
        Assert.Equal("http://localhost:1234/callback", q["redirect_uri"]);
        Assert.Equal(OAuthClient.Scopes, q["scope"]);
        Assert.Equal(Pkce.Challenge("verifier-123"), q["code_challenge"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Equal("state-xyz", q["state"]);
    }

    private static Dictionary<string, string> OAuthClient_ParseQuery(string q) =>
        q.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));

    [Fact]
    public void SplitsPastedCode()
    {
        Assert.Equal(("abc", "def"), OAuthClient.SplitPastedCode(" abc#def "));
        Assert.Equal(("abc", (string?)null), OAuthClient.SplitPastedCode("abc"));
    }

    [Fact]
    public void TokenResponseKeepsOldRefreshWhenAbsent()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var t = OAuthClient.ParseTokenResponse("""{"access_token":"A","expires_in":3600}""", now, "OLD");
        Assert.Equal("A", t.AccessToken);
        Assert.Equal("OLD", t.RefreshToken);
        Assert.Equal(now.AddHours(1), t.ExpiresAt);
        var t2 = OAuthClient.ParseTokenResponse("""{"access_token":"B","refresh_token":"NEW","expires_in":60}""", now, "OLD");
        Assert.Equal("NEW", t2.RefreshToken);
    }
}

public class CredentialTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ParsesValidCredential()
    {
        var exp = Now.AddHours(1).ToUnixTimeMilliseconds();
        var r = ClaudeCodeCredentials.Parse($$$"""{"claudeAiOauth":{"accessToken":"fake-token","expiresAt":{{{exp}}}}}""", Now);
        Assert.Equal(CredentialStatus.Ok, r.Status);
        Assert.Equal("fake-token", r.AccessToken);
    }

    [Fact]
    public void ExpiredCredential()
    {
        var exp = Now.AddMinutes(-1).ToUnixTimeMilliseconds();
        var r = ClaudeCodeCredentials.Parse($$$"""{"claudeAiOauth":{"accessToken":"fake","expiresAt":{{{exp}}}}}""", Now);
        Assert.Equal(CredentialStatus.Expired, r.Status);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"claudeAiOauth":{}}""")]
    public void MissingCredential(string json) =>
        Assert.Equal(CredentialStatus.Missing, ClaudeCodeCredentials.Parse(json, Now).Status);

    [Fact]
    public void InvalidJson() => Assert.Equal(CredentialStatus.Invalid, ClaudeCodeCredentials.Parse("{nope", Now).Status);
}
