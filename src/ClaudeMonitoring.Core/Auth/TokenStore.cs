using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ClaudeMonitoring.Core.Auth;

/// <summary>Stores browser-login tokens encrypted with DPAPI (current user scope).</summary>
public sealed class TokenStore(string directory)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ClaudeMonitoring.Tokens.v1");

    public TokenStore() : this(AppPaths.TokensDir)
    {
    }

    private string PathFor(string tokenId) => Path.Combine(directory, AppPaths.SafeFileName(tokenId) + ".bin");

    public void Save(string tokenId, OAuthTokens tokens)
    {
        Directory.CreateDirectory(directory);
        var plain = JsonSerializer.SerializeToUtf8Bytes(tokens);
        var protectedBytes = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        CryptographicOperations.ZeroMemory(plain);
        var path = PathFor(tokenId);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, protectedBytes);
        File.Move(tmp, path, overwrite: true);
    }

    public OAuthTokens? Load(string tokenId)
    {
        try
        {
            var path = PathFor(tokenId);
            if (!File.Exists(path)) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            try
            {
                return JsonSerializer.Deserialize<OAuthTokens>(plain);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch (Exception ex)
        {
            Log.Error("token load failed", ex);
            return null;
        }
    }

    public void Delete(string tokenId)
    {
        try
        {
            File.Delete(PathFor(tokenId));
        }
        catch (Exception ex)
        {
            Log.Error("token delete failed", ex);
        }
    }
}
