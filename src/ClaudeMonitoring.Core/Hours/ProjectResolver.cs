using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ClaudeMonitoring.Core.Hours;

/// <summary>
/// Maps a working directory to a project name: git common dir (worktrees collapse to the main repo),
/// then the &lt;repo&gt;/.claude/worktrees/&lt;x&gt; pattern, then the longest known project prefix, then the folder name.
/// </summary>
public sealed partial class ProjectResolver
{
    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, string?> _gitRoot;

    public ProjectResolver(IEnumerable<KeyValuePair<string, string>>? known = null, Func<string, string?>? gitRoot = null)
    {
        _gitRoot = gitRoot ?? GitRepoRoot;
        if (known is not null)
        {
            foreach (var kv in known) _cache[Normalize(kv.Key)] = kv.Value;
        }
    }

    /// <summary>Raised when a new cwd was resolved (to persist in the projects table).</summary>
    public event Action<string, string>? Resolved;

    public string Resolve(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return "(sem projeto)";
        var key = Normalize(cwd);
        if (_cache.TryGetValue(key, out var cached)) return cached;

        string? project = null;
        var root = _gitRoot(cwd);
        if (!string.IsNullOrEmpty(root)) project = BaseName(root);
        project ??= ResolveWithoutGit(key, _cache);
        _cache[key] = project;
        Resolved?.Invoke(cwd, project);
        return project;
    }

    [GeneratedRegex(@"^(.*?)[\\/]\.claude[\\/]worktrees[\\/][^\\/]+", RegexOptions.IgnoreCase)]
    private static partial Regex WorktreePattern();

    /// <summary>Fallbacks used when git is unavailable or the folder no longer exists.</summary>
    public static string ResolveWithoutGit(string cwd, IReadOnlyDictionary<string, string> known)
    {
        var norm = Normalize(cwd);
        var m = WorktreePattern().Match(norm);
        if (m.Success && m.Groups[1].Value.Length > 0) return BaseName(m.Groups[1].Value);

        string? best = null;
        var bestLen = -1;
        foreach (var (knownCwd, project) in known)
        {
            var k = Normalize(knownCwd);
            if (k.Length > bestLen && norm.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase))
            {
                best = project;
                bestLen = k.Length;
            }
        }
        return best ?? BaseName(norm);
    }

    internal static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');

    private static string BaseName(string path)
    {
        var n = Normalize(path);
        var idx = n.LastIndexOf('\\');
        var name = idx >= 0 ? n[(idx + 1)..] : n;
        return string.IsNullOrEmpty(name) ? n : name;
    }

    /// <summary>Runs <c>git -C cwd rev-parse --path-format=absolute --git-common-dir</c> without a window.</summary>
    public static string? GitRepoRoot(string cwd)
    {
        try
        {
            if (!Directory.Exists(cwd)) return null;
            var psi = new ProcessStartInfo("git")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-C");
            psi.ArgumentList.Add(cwd);
            psi.ArgumentList.Add("rev-parse");
            psi.ArgumentList.Add("--path-format=absolute");
            psi.ArgumentList.Add("--git-common-dir");
            using var p = Process.Start(psi);
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(3000))
            {
                try { p.Kill(true); } catch { /* ignore */ }
                return null;
            }
            if (p.ExitCode != 0) return null;
            var commonDir = output.Result.Trim();
            if (string.IsNullOrEmpty(commonDir)) return null;
            commonDir = Normalize(commonDir);
            // <repo>\.git -> <repo>; bare repos keep their own folder
            return commonDir.EndsWith("\\.git", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(commonDir)
                : commonDir;
        }
        catch
        {
            return null;
        }
    }
}
