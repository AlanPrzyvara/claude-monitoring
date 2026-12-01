using System.Text;
using System.Text.RegularExpressions;

namespace ClaudeMonitoring.Core;

/// <summary>
/// Text for the "Diagnóstico" section: system facts plus the end of app.log, with anything private removed so it
/// can be pasted into a GitHub issue (user folder, Apps Script URLs, tokens, e-mails).
/// </summary>
public static partial class Diagnostics
{
    /// <summary>Last <paramref name="max"/> lines of app.log (and app.log.old when the current file is short).</summary>
    public static List<string> LogTail(int max, string? path = null)
    {
        path ??= AppPaths.LogPath;
        var lines = new List<string>();
        try
        {
            foreach (var p in new[] { path + ".old", path })
            {
                if (!File.Exists(p)) continue;
                using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);
                while (reader.ReadLine() is { } line) lines.Add(line);
            }
        }
        catch (Exception ex)
        {
            lines.Add("(não foi possível ler o log: " + ex.Message + ")");
        }
        return lines.Count > max ? lines[^max..] : lines;
    }

    public static bool IsError(string line) => line.Length > 20 && line.AsSpan(20).StartsWith("ERROR");

    [GeneratedRegex(@"https://script\.google(?:usercontent)?\.com/\S*", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptUrl();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"\b(sk-ant-[A-Za-z0-9_-]+|ey[A-Za-z0-9_-]{20,}\.[A-Za-z0-9._-]+)")]
    private static partial Regex Token();

    [GeneratedRegex(@"(?i)(token|secret|password|authorization)(\s*[=:]\s*)\S+")]
    private static partial Regex KeyValueSecret();

    /// <summary>Removes the user folder, spreadsheet URLs, tokens and e-mail addresses from a text.</summary>
    public static string Redact(string text, string? userProfile = null)
    {
        userProfile ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (userProfile.Length > 3)
        {
            text = text.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
            text = text.Replace(userProfile.Replace('\\', '/'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }
        text = ScriptUrl().Replace(text, "<url da planilha>");
        text = Token().Replace(text, "<token>");
        text = KeyValueSecret().Replace(text, "$1$2<oculto>");
        text = Email().Replace(text, "<e-mail>");
        return text;
    }

    /// <summary>Full report: the given facts ("Versão: 0.6.0", …) followed by the last log lines, redacted.</summary>
    public static string Report(IEnumerable<(string Key, string Value)> facts, IEnumerable<string> log)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Claude Monitoring — diagnóstico");
        sb.AppendLine();
        foreach (var (k, v) in facts) sb.AppendLine($"- {k}: {v}");
        sb.AppendLine();
        sb.AppendLine("### Log recente");
        sb.AppendLine("```");
        foreach (var l in log) sb.AppendLine(l);
        sb.AppendLine("```");
        return Redact(sb.ToString());
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        < 0 => "—",
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.#} MB",
    };
}
