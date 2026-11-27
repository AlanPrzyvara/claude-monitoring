using ClaudeMonitoring.Core.Accounts;

namespace ClaudeMonitoring.Core.Hours;

/// <summary>
/// Default colour per project: a stable hash picks a preferred slot of <see cref="Palette"/> and collisions probe
/// to the next free slot (projects are visited in name order, so the result does not depend on the period shown).
/// User overrides always win and their colours are kept out of the defaults while slots remain.
/// </summary>
public static class ProjectColors
{
    /// <summary>12 hues spread around the wheel, bright enough for the dark theme.</summary>
    public static readonly string[] Palette =
    [
        "#6FA8FF", // blue
        "#FF7A93", // rose
        "#5FD39A", // green
        "#F2C14E", // yellow
        "#A98BFF", // violet
        "#4FD1C5", // teal
        "#FF9E5E", // orange
        "#FF85C8", // pink
        "#A6DA6A", // lime
        "#6CC4FF", // sky
        "#D38BF5", // purple
        "#C9B58A", // sand
    ];

    public static Dictionary<string, string> Assign(IEnumerable<string> projects, IReadOnlyDictionary<string, string>? overrides = null)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (overrides is not null)
        {
            var ci = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in overrides) ci[k] = v;
            overrides = ci;
        }
        var names = projects.Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<string>();
        foreach (var name in names)
        {
            if (overrides is not null && overrides.TryGetValue(name, out var custom) && HexColor.Normalize(custom) is { } hex)
            {
                result[name] = hex;
                used.Add(hex);
            }
            else
            {
                pending.Add(name);
            }
        }
        foreach (var name in pending)
        {
            var start = (int)(StableHash(name.ToLowerInvariant()) % (uint)Palette.Length);
            var pick = Palette[start];
            for (var i = 0; i < Palette.Length; i++)
            {
                var candidate = Palette[(start + i) % Palette.Length];
                if (used.Contains(candidate)) continue;
                pick = candidate;
                break;
            }
            result[name] = pick;
            used.Add(pick);
        }
        return result;
    }

    /// <summary>FNV-1a 32-bit (string.GetHashCode is randomized per process).</summary>
    public static uint StableHash(string text)
    {
        var h = 2166136261u;
        foreach (var c in text)
        {
            h ^= c;
            h *= 16777619u;
        }
        return h;
    }
}
