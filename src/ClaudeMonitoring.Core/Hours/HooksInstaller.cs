using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClaudeMonitoring.Core.Hours;

/// <summary>
/// Adds/removes the ClaudeMonitoring.Hook command in a Claude Code settings.json (hooks section).
/// Only entries whose command contains "ClaudeMonitoring.Hook" are ever touched.
/// </summary>
public static class HooksInstaller
{
    public const string Marker = "ClaudeMonitoring.Hook";
    public const string HookExeName = "ClaudeMonitoring.Hook.exe";
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string BuildCommand(string exePath, string accountLabel)
    {
        var label = accountLabel.Contains(' ') || accountLabel.Contains('"') ? $"\"{accountLabel.Replace("\"", "")}\"" : accountLabel;
        return $"\"{exePath}\" --account {label}";
    }

    public static string SettingsPath(string configDir) => Path.Combine(configDir, "settings.json");

    public static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new JsonObject();
        return JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
               ?? throw new JsonException("settings.json não é um objeto JSON.");
    }

    public static bool IsInstalled(JsonObject settings) =>
        settings["hooks"] is JsonObject hooks &&
        hooks.Any(kv => kv.Value is JsonArray arr && arr.Any(EntryHasMarker));

    /// <summary>Returns a copy of the settings with our hook appended to every event (idempotent).</summary>
    public static JsonObject Install(JsonObject settings, string command)
    {
        var result = Uninstall(settings);
        if (result["hooks"] is not JsonObject hooks)
        {
            hooks = new JsonObject();
            result["hooks"] = hooks;
        }
        foreach (var ev in HookEventNames.All)
        {
            if (hooks[ev] is not JsonArray arr)
            {
                arr = new JsonArray();
                hooks[ev] = arr;
            }
            arr.Add(new JsonObject
            {
                ["matcher"] = "",
                ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command }),
            });
        }
        return result;
    }

    /// <summary>Returns a copy of the settings without any of our hook commands; other hooks are preserved.</summary>
    public static JsonObject Uninstall(JsonObject settings)
    {
        var result = (JsonObject)settings.DeepClone();
        if (result["hooks"] is not JsonObject hooks) return result;
        foreach (var key in hooks.Select(kv => kv.Key).ToList())
        {
            if (hooks[key] is not JsonArray arr) continue;
            for (var i = arr.Count - 1; i >= 0; i--)
            {
                if (arr[i] is not JsonObject entry || entry["hooks"] is not JsonArray inner) continue;
                for (var j = inner.Count - 1; j >= 0; j--)
                {
                    if (IsOurs(inner[j])) inner.RemoveAt(j);
                }
                if (inner.Count == 0) arr.RemoveAt(i);
            }
            if (arr.Count == 0) hooks.Remove(key);
        }
        if (hooks.Count == 0) result.Remove("hooks");
        return result;
    }

    private static bool EntryHasMarker(JsonNode? entry) =>
        entry is JsonObject o && o["hooks"] is JsonArray inner && inner.Any(IsOurs);

    private static bool IsOurs(JsonNode? hook) =>
        hook is JsonObject h && h["command"] is JsonValue v && v.TryGetValue<string>(out var cmd) &&
        cmd.Contains(Marker, StringComparison.OrdinalIgnoreCase);

    /// <summary>Commands of our hooks (there is one per event; all normally identical).</summary>
    public static List<string> OurCommands(JsonObject settings)
    {
        var list = new List<string>();
        if (settings["hooks"] is not JsonObject hooks) return list;
        foreach (var (_, value) in hooks)
        {
            if (value is not JsonArray arr) continue;
            foreach (var entry in arr)
            {
                if (entry is not JsonObject o || o["hooks"] is not JsonArray inner) continue;
                foreach (var h in inner)
                {
                    if (IsOurs(h) && h!["command"]!.GetValue<string>() is { } cmd) list.Add(cmd);
                }
            }
        }
        return list;
    }

    /// <summary>True when every installed hook of ours runs <paramref name="exePath"/> (false when none is installed).</summary>
    public static bool PointsTo(JsonObject settings, string exePath)
    {
        var cmds = OurCommands(settings);
        return cmds.Count > 0 && cmds.All(c => c.StartsWith($"\"{exePath}\"", StringComparison.OrdinalIgnoreCase));
    }

    public static string Serialize(JsonObject settings) => settings.ToJsonString(Indented);

    /// <summary>Writes the new settings after backing up the current file to settings.json.bak-claudemonitoring-&lt;epoch&gt;.</summary>
    public static string? WriteWithBackup(string configDir, JsonObject settings)
    {
        var path = SettingsPath(configDir);
        string? backup = null;
        if (File.Exists(path))
        {
            backup = $"{path}.bak-claudemonitoring-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            File.Copy(path, backup, overwrite: false);
        }
        Directory.CreateDirectory(configDir);
        var tmp = path + ".tmp-claudemonitoring";
        File.WriteAllText(tmp, Serialize(settings) + Environment.NewLine);
        File.Move(tmp, path, overwrite: true);
        return backup;
    }

    public static JsonObject Load(string configDir)
    {
        var path = SettingsPath(configDir);
        return Parse(File.Exists(path) ? File.ReadAllText(path) : null);
    }
}
