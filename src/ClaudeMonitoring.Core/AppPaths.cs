namespace ClaudeMonitoring.Core;

/// <summary>Well-known file locations used by the app.</summary>
public static class AppPaths
{
    public const string AppName = "Claude Monitoring";

    public static string DataDir { get; set; } = Environment.GetEnvironmentVariable("CLAUDE_MONITORING_DATA_DIR") is { Length: > 0 } overrideDir ? overrideDir : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeMonitoring");

    /// <summary>
    /// Velopack package id. The installer puts the app in %LOCALAPPDATA%\&lt;PackId&gt; and deletes that folder on
    /// uninstall, so it must never be the data folder (%LOCALAPPDATA%\ClaudeMonitoring).
    /// </summary>
    public const string PackId = "ClaudeMonitoring.App";

    public static string InstallRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), PackId);

    /// <summary>Default data folder (ignores the CLAUDE_MONITORING_DATA_DIR override).</summary>
    public static string DefaultDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeMonitoring");

    /// <summary>True when the data folder could be removed together with the installation.</summary>
    public static bool DataInsideInstall(string dataDir, string installRoot)
    {
        var d = Path.GetFullPath(dataDir).TrimEnd('\\', '/') + "\\";
        var i = Path.GetFullPath(installRoot).TrimEnd('\\', '/') + "\\";
        return d.StartsWith(i, StringComparison.OrdinalIgnoreCase) || i.StartsWith(d, StringComparison.OrdinalIgnoreCase);
    }

    public static string DatabasePath => Path.Combine(DataDir, "usage.sqlite");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string TokensDir => Path.Combine(DataDir, "tokens");
    public static string EventsDir => Path.Combine(DataDir, "events");
    public static string LogPath => Path.Combine(DataDir, "app.log");

    /// <summary>Default Claude Code configuration directory (honours CLAUDE_CONFIG_DIR).</summary>
    public static string DefaultClaudeConfigDir
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (!string.IsNullOrWhiteSpace(env)) return env;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        }
    }

    public static string EnsureDataDir()
    {
        Directory.CreateDirectory(DataDir);
        return DataDir;
    }

    /// <summary>Events file for an account; the label is sanitised to a safe file name.</summary>
    public static string EventsFileFor(string accountLabel) =>
        Path.Combine(EventsDir, SafeFileName(accountLabel) + ".jsonl");

    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        var s = new string(chars);
        return string.IsNullOrEmpty(s) ? "default" : s;
    }
}
