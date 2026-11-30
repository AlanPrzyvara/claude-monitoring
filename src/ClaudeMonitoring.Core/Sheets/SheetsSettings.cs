using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ClaudeMonitoring.Core.Sheets;

/// <summary>Google Sheets sync options (non-secret part; URL and token live in <see cref="SheetsSecretStore"/>).</summary>
public sealed class SheetsSettings
{
    public const string DefaultStart = "2026-12-01";

    public bool Enabled { get; set; }

    /// <summary>"yyyy-MM-dd": tabs before this month and notes before this day are never touched.</summary>
    public string StartDate { get; set; } = DefaultStart;

    public string TabPattern { get; set; } = TabNamePattern.Default;

    public DateTime Start => DateTime.TryParseExact(StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
        ? d
        : new DateTime(2026, 12, 1);

    public void Normalize()
    {
        if (!DateTime.TryParseExact(StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) StartDate = DefaultStart;
        if (!new TabNamePattern(TabPattern).IsValid) TabPattern = TabNamePattern.Default;
    }
}

/// <summary>Web App URL + shared token (DPAPI, current user): together they give write access to the sheet.</summary>
public sealed class SheetsSecretStore(string path)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ClaudeMonitoring.Sheets.v1");

    public SheetsSecretStore() : this(Path.Combine(AppPaths.DataDir, "sheets.bin"))
    {
    }

    public sealed record Secret(string Url, string Token);

    public Secret Load()
    {
        try
        {
            if (!File.Exists(path)) return new Secret("", "");
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Secret>(plain) ?? new Secret("", "");
        }
        catch (Exception ex)
        {
            Log.Error("sheets secret load failed", ex);
            return new Secret("", "");
        }
    }

    public void Save(Secret secret)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(secret), Entropy, DataProtectionScope.CurrentUser);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Random URL-safe token (32 bytes).</summary>
    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
