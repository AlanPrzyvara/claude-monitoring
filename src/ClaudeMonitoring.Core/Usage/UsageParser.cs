using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClaudeMonitoring.Core.Usage;

/// <summary>Tolerant parser for the /api/oauth/usage response.</summary>
public static partial class UsageParser
{
    public static UsageData Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new UsageData(null, null);
        }
        return new UsageData(ParseWindow(root, "five_hour"), ParseWindow(root, "seven_day"));
    }

    private static UsageWindow? ParseWindow(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        double? utilization = null;
        if (el.TryGetProperty("utilization", out var u))
        {
            if (u.ValueKind == JsonValueKind.Number && u.TryGetDouble(out var d)) utilization = d;
            else if (u.ValueKind == JsonValueKind.String &&
                     double.TryParse(u.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ds)) utilization = ds;
        }
        DateTimeOffset? resets = null;
        if (el.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String)
        {
            resets = ParseIso(r.GetString());
        }
        return new UsageWindow(utilization, resets);
    }

    [GeneratedRegex(@"\.(\d{7})\d+")]
    private static partial Regex LongFraction();

    /// <summary>Parses ISO-8601 timestamps with or without fractional seconds. Assumes UTC when no offset.</summary>
    public static DateTimeOffset? ParseIso(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = LongFraction().Replace(value.Trim(), ".$1");
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto)
            ? dto
            : null;
    }
}
