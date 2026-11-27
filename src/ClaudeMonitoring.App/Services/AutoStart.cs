using Microsoft.Win32;

namespace ClaudeMonitoring.App.Services;

/// <summary>"Iniciar com o Windows" via HKCU\Software\Microsoft\Windows\CurrentVersion\Run.</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ClaudeMonitoring";

    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string s && s.Length > 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Core.Log.Error("autostart toggle failed", ex);
        }
    }

    /// <summary>Keeps the registered path current if the exe moved.</summary>
    public static void RefreshPathIfEnabled()
    {
        if (IsEnabled) SetEnabled(true);
    }
}
