using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Hours;

namespace ClaudeMonitoring.App.Services;

/// <summary>Keeps external references to the exe (autostart, Claude Code hooks) correct across installs/updates.</summary>
internal static class InstallMaintenance
{
    public static string HookExePath => Path.Combine(AppContext.BaseDirectory, HooksInstaller.HookExeName);

    /// <summary>Dev runs (isolated data dir) must not touch the user's registry or Claude Code settings.</summary>
    public static bool IsDevRun => Environment.GetEnvironmentVariable("CLAUDE_MONITORING_DATA_DIR") is { Length: > 0 };

    private static IEnumerable<(AccountConfig Account, string Dir)> Targets(AppSettings settings)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in settings.Accounts)
        {
            var dir = a.EffectiveConfigDir;
            if (string.IsNullOrEmpty(dir) || !seen.Add(Path.GetFullPath(dir))) continue;
            yield return (a, dir);
        }
    }

    /// <summary>
    /// On startup: if our hooks are installed but run an exe from another folder (e.g. an old dist build), rewrite
    /// them to this exe; refresh the autostart path. Only our entries are touched (with backup).
    /// </summary>
    public static void RepairPaths(AppSettings settings)
    {
        if (IsDevRun) return;
        AutoStart.RefreshPathIfEnabled();
        if (!File.Exists(HookExePath)) return;
        foreach (var (account, dir) in Targets(settings))
        {
            try
            {
                var json = HooksInstaller.Load(dir);
                if (!HooksInstaller.IsInstalled(json) || HooksInstaller.PointsTo(json, HookExePath)) continue;
                HooksInstaller.WriteWithBackup(dir, HooksInstaller.Install(json, HooksInstaller.BuildCommand(HookExePath, account.Label)));
                Log.Info($"hooks repointed to {HookExePath} in {dir}");
            }
            catch (Exception ex)
            {
                Log.Error($"hooks repoint failed for {dir}", ex);
            }
        }
    }

    /// <summary>
    /// Velopack uninstall hook: removes only our Claude Code hook entries and the autostart value.
    /// The data folder (%LOCALAPPDATA%\ClaudeMonitoring) is kept.
    /// </summary>
    public static void BeforeUninstall()
    {
        try
        {
            var settings = new SettingsStore().Load();
            foreach (var (_, dir) in Targets(settings))
            {
                try
                {
                    var json = HooksInstaller.Load(dir);
                    if (HooksInstaller.IsInstalled(json)) HooksInstaller.WriteWithBackup(dir, HooksInstaller.Uninstall(json));
                }
                catch (Exception ex)
                {
                    Log.Error($"uninstall: hooks removal failed for {dir}", ex);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("uninstall: settings load failed", ex);
        }
        try
        {
            AutoStart.SetEnabled(false);
        }
        catch (Exception ex)
        {
            Log.Error("uninstall: autostart removal failed", ex);
        }
        Log.Info("uninstall cleanup done (data kept)");
    }
}
