using System.Text;
using ClaudeMonitoring.Core;
using ClaudeMonitoring.Core.Accounts;
using ClaudeMonitoring.Core.Hours;

namespace ClaudeMonitoring.App;

/// <summary>"Ativar/Desativar rastreamento de horas…": installs the optional Claude Code hooks for exact tracking.</summary>
public partial class App
{
    private static string HookExePath => Path.Combine(AppContext.BaseDirectory, HooksInstaller.HookExeName);

    private IEnumerable<(AccountConfig Account, string Dir)> HookTargets()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in Settings.Accounts)
        {
            var dir = a.EffectiveConfigDir;
            if (string.IsNullOrEmpty(dir) || !seen.Add(Path.GetFullPath(dir))) continue;
            yield return (a, dir);
        }
    }

    private bool AnyHooksInstalled()
    {
        foreach (var (_, dir) in HookTargets())
        {
            try
            {
                if (HooksInstaller.IsInstalled(HooksInstaller.Load(dir))) return true;
            }
            catch
            {
                // unreadable settings: treat as not installed
            }
        }
        return false;
    }

    partial void OnHooksStarted() => _tray?.SetHooksActive(AnyHooksInstalled());

    partial void ToggleHoursTrackingCore() => _ = ToggleHoursTrackingAsync();

    private async Task ToggleHoursTrackingAsync()
    {
        if (_window is null) return;
        if (!_window.IsShown) _window.ShowWindow();
        var install = !AnyHooksInstalled();
        var targets = HookTargets().ToList();
        if (targets.Count == 0)
        {
            await ConfirmAsync(null, "Rastreamento de horas", "Nenhuma conta tem uma pasta do Claude Code configurada.", "OK", null);
            return;
        }
        if (install && !File.Exists(HookExePath))
        {
            await ConfirmAsync(null, "Rastreamento de horas", $"Não encontrei {HooksInstaller.HookExeName} ao lado do app ({AppContext.BaseDirectory}).", "OK", null);
            return;
        }

        var preview = new StringBuilder();
        if (install)
        {
            preview.AppendLine("As horas já são estimadas pelas transcrições. Os hooks deixam o registro exato e ao vivo.");
            preview.AppendLine();
            preview.AppendLine("Será adicionado (com backup settings.json.bak-claudemonitoring-<data>) em:");
        }
        else
        {
            preview.AppendLine("Os hooks do Claude Monitoring serão removidos (com backup). Outros hooks não são alterados:");
        }
        foreach (var (account, dir) in targets)
        {
            preview.AppendLine();
            preview.AppendLine($"• {HooksInstaller.SettingsPath(dir)} ({account.Label})");
            if (install)
            {
                preview.AppendLine($"  eventos: {string.Join(", ", HookEventNames.All)}");
                preview.AppendLine($"  {{\"matcher\":\"\",\"hooks\":[{{\"type\":\"command\",\"command\":{System.Text.Json.JsonSerializer.Serialize(HooksInstaller.BuildCommand(HookExePath, account.Label))}}}]}}");
            }
        }
        if (install)
        {
            preview.AppendLine();
            preview.AppendLine("Sessões já abertas do Claude Code passam a usar os hooks após reiniciar.");
        }

        var ok = await ConfirmAsync(null, install ? "Ativar rastreamento de horas" : "Desativar rastreamento de horas",
            preview.ToString(), install ? "Ativar" : "Desativar");
        if (!ok) return;

        var errors = new List<string>();
        foreach (var (account, dir) in targets)
        {
            try
            {
                var settings = HooksInstaller.Load(dir);
                var updated = install
                    ? HooksInstaller.Install(settings, HooksInstaller.BuildCommand(HookExePath, account.Label))
                    : HooksInstaller.Uninstall(settings);
                HooksInstaller.WriteWithBackup(dir, updated);
                _hours?.MarkHooksInstalled(account.Id, install);
            }
            catch (Exception ex)
            {
                Log.Error($"hooks {(install ? "install" : "uninstall")} failed for {dir}", ex);
                errors.Add($"{dir}: {ex.Message}");
            }
        }
        _tray?.SetHooksActive(AnyHooksInstalled());
        if (errors.Count > 0)
        {
            await ConfirmAsync(null, "Rastreamento de horas", "Algumas pastas falharam:\n" + string.Join("\n", errors), "OK", null);
        }
    }
}
