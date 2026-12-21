using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClaudeMonitoring.Core.Accounts;

public static class AccountKinds
{
    public const string ClaudeCode = "claudeCode";
    public const string Browser = "browser";
}

public sealed class AccountConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "Claude";

    /// <summary><see cref="AccountKinds.ClaudeCode"/> or <see cref="AccountKinds.Browser"/>.</summary>
    public string Kind { get; set; } = AccountKinds.ClaudeCode;

    /// <summary>Claude Code config dir (credential + transcripts). Optional for browser accounts (hours only).</summary>
    public string? ConfigDir { get; set; }

    /// <summary>Token id in the DPAPI token store (browser accounts).</summary>
    public string? TokenId { get; set; }

    /// <summary>Email shown for browser accounts, when the profile endpoint returns one.</summary>
    public string? Email { get; set; }

    [JsonIgnore]
    public bool IsBrowser => Kind == AccountKinds.Browser;

    /// <summary>Directory whose transcripts/settings belong to this account (may be null for browser accounts).</summary>
    [JsonIgnore]
    public string? EffectiveConfigDir => !string.IsNullOrWhiteSpace(ConfigDir)
        ? ConfigDir
        : Kind == AccountKinds.ClaudeCode ? AppPaths.DefaultClaudeConfigDir : null;
}

public sealed class AppSettings
{
    public List<AccountConfig> Accounts { get; set; } = [];
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }

    /// <summary>Monitor + position relative to its work area (preferred over <see cref="WindowX"/>/<see cref="WindowY"/>).</summary>
    public Windowing.WindowPlacement? WindowPlacement { get; set; }

    /// <summary>Temporarily hides the floating window while another app is fullscreen on its monitor.</summary>
    public bool HideInFullscreen { get; set; } = true;
    public double Zoom { get; set; } = 1.0;
    public bool Pinned { get; set; } = true;

    /// <summary>Floating window shows only the rings (no header text, cards or drawer).</summary>
    public bool Compact { get; set; }
    public bool DrawerOpen { get; set; }
    public string DrawerTab { get; set; } = "hours";
    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>Usage percentages that notify (once per window each). Missing in older settings → 80% only.</summary>
    public List<int> AlertThresholds { get; set; } = [Alerts.AlertLogic.DefaultThreshold];

    /// <summary>Notify once per session when the forecast says 100% is less than 30 min away.</summary>
    public bool ForecastAlertEnabled { get; set; }
    public bool WindowVisible { get; set; } = true;
    public AppearanceSettings Appearance { get; set; } = new();
    public List<ShortcutBinding> Shortcuts { get; set; } = [];
    public Sheets.SheetsSettings Sheets { get; set; } = new();
    public Storage.BackupSettings Backup { get; set; } = new();

    /// <summary>Overtime the company accepts per month (all extra types), pre-selected when exporting extras; 0 = no limit.</summary>
    public int ExtraLimitMinutes { get; set; } = 40 * 60;

    /// <summary>Dashboard window bounds (physical pixels), null = default.</summary>
    public int[]? DashboardBounds { get; set; }

    public const double MinZoom = 0.6;
    public const double MaxZoom = 2.5;

    public static AppSettings CreateDefault() => new()
    {
        Accounts =
        [
            new AccountConfig { Label = "Claude", Kind = AccountKinds.ClaudeCode, ConfigDir = AppPaths.DefaultClaudeConfigDir },
        ],
    };

    public void Normalize()
    {
        ExtraLimitMinutes = Math.Clamp(ExtraLimitMinutes, 0, Notes.NoteDurations.MaxMinutes);
        Zoom = Math.Clamp(double.IsFinite(Zoom) ? Zoom : 1, MinZoom, MaxZoom);
        if (WindowPlacement is { IsValid: false }) WindowPlacement = null; // falls back to WindowX/WindowY
        Appearance ??= new AppearanceSettings();
        Appearance.Normalize();
        Backup ??= new Storage.BackupSettings();
        Backup.Keep = Math.Clamp(Backup.Keep, Storage.BackupSettings.MinKeep, Storage.BackupSettings.MaxKeep);
        Shortcuts = ClaudeMonitoring.Core.Accounts.Shortcuts.Normalize(Shortcuts);
        Sheets ??= new Sheets.SheetsSettings();
        Sheets.Normalize();
        AlertThresholds = AlertThresholds is null ? [Alerts.AlertLogic.DefaultThreshold] : AlertThresholds.Where(t => t is > 0 and <= 100).Distinct().Order().ToList();
        if (Accounts.Count == 0)
        {
            Accounts.AddRange(CreateDefault().Accounts);
        }
        foreach (var a in Accounts)
        {
            if (string.IsNullOrWhiteSpace(a.Id)) a.Id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(a.Label)) a.Label = "Claude";
        }
    }
}

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _gate = new();

    public SettingsStore() : this(AppPaths.SettingsPath)
    {
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
                if (s is not null)
                {
                    s.Normalize();
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("settings load failed", ex);
        }
        var d = AppSettings.CreateDefault();
        d.Normalize();
        return d;
    }

    public void Save(AppSettings settings)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception ex)
            {
                Log.Error("settings save failed", ex);
            }
        }
    }
}
