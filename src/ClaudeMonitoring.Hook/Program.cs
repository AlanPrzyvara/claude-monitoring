// ClaudeMonitoring.Hook: Claude Code hook command. Reads the hook JSON from stdin and appends one
// compact line to %LOCALAPPDATA%\ClaudeMonitoring\events\<account>.jsonl. Prints nothing and always exits 0,
// so it can never block or break Claude Code.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

try
{
    var account = "default";
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (args[i] == "--account") account = args[i + 1];
    }

    string input;
    using (var stdin = Console.OpenStandardInput())
    using (var reader = new StreamReader(stdin, new UTF8Encoding(false)))
    {
        input = reader.ReadToEnd();
    }
    if (string.IsNullOrWhiteSpace(input)) return 0;

    using var doc = JsonDocument.Parse(input);
    var root = doc.RootElement;
    string? Get(string name) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    var ev = Get("hook_event_name");
    var session = Get("session_id");
    if (string.IsNullOrEmpty(ev) || string.IsNullOrEmpty(session)) return 0;

    var line = new JsonObject
    {
        ["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        ["event"] = ev,
        ["session_id"] = session,
        ["cwd"] = Get("cwd"),
        ["transcript_path"] = Get("transcript_path"),
        ["tool_name"] = Get("tool_name"),
        ["notification_type"] = Get("notification_type"),
    }.ToJsonString() + "\n";

    var dataDir = Environment.GetEnvironmentVariable("CLAUDE_MONITORING_DATA_DIR") is { Length: > 0 } d
        ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeMonitoring");
    var dir = Path.Combine(dataDir, "events");
    Directory.CreateDirectory(dir);
    var path = Path.Combine(dir, SafeFileName(account) + ".jsonl");
    var bytes = Encoding.UTF8.GetBytes(line);

    // several hooks may fire at once: take an exclusive write handle and retry briefly
    for (var attempt = 0; attempt < 20; attempt++)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            fs.Write(bytes, 0, bytes.Length);
            break;
        }
        catch (IOException)
        {
            Thread.Sleep(25);
        }
    }
}
catch
{
    // never fail the hook
}
return 0;

static string SafeFileName(string name)
{
    var invalid = Path.GetInvalidFileNameChars();
    var s = new string(name.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
    return string.IsNullOrEmpty(s) ? "default" : s;
}
