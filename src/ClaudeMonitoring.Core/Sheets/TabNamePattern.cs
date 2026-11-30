using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudeMonitoring.Core.Sheets;

/// <summary>
/// Month tab names such as "Dez26" (pattern "MMMyy"). Tokens: MMM = pt-BR month abbreviation (Jan, Fev, Mar, Abr,
/// Mai, Jun, Jul, Ago, Set, Out, Nov, Dez), MM = 01..12, yyyy = 2026, yy = 26; anything else is literal.
/// </summary>
public sealed class TabNamePattern
{
    public const string Default = "MMMyy";

    public static readonly string[] Months = ["Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez"];

    private readonly Regex _regex;
    private readonly List<string> _tokens = [];

    public TabNamePattern(string? pattern)
    {
        Pattern = string.IsNullOrWhiteSpace(pattern) ? Default : pattern.Trim();
        var sb = new StringBuilder("^");
        var i = 0;
        while (i < Pattern.Length)
        {
            if (Starts("yyyy")) { sb.Append(@"(\d{4})"); _tokens.Add("yyyy"); i += 4; }
            else if (Starts("MMM")) { sb.Append('(').Append(string.Join('|', Months)).Append(')'); _tokens.Add("MMM"); i += 3; }
            else if (Starts("MM")) { sb.Append(@"(\d{2})"); _tokens.Add("MM"); i += 2; }
            else if (Starts("yy")) { sb.Append(@"(\d{2})"); _tokens.Add("yy"); i += 2; }
            else { sb.Append(Regex.Escape(Pattern[i].ToString())); i++; }
        }
        sb.Append('$');
        _regex = new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        bool Starts(string token) => string.CompareOrdinal(Pattern, i, token, 0, token.Length) == 0;
    }

    public string Pattern { get; }

    /// <summary>True when the pattern has both a month and a year token.</summary>
    public bool IsValid => _tokens.Any(t => t is "MMM" or "MM") && _tokens.Any(t => t is "yy" or "yyyy");

    /// <summary>(year, month) of a tab name, or null when it does not follow the pattern.</summary>
    public (int Year, int Month)? Parse(string name)
    {
        var m = _regex.Match(name.Trim());
        if (!m.Success) return null;
        int? year = null, month = null;
        for (var t = 0; t < _tokens.Count; t++)
        {
            var v = m.Groups[t + 1].Value;
            switch (_tokens[t])
            {
                case "yyyy": year = int.Parse(v, CultureInfo.InvariantCulture); break;
                case "yy": year = 2000 + int.Parse(v, CultureInfo.InvariantCulture); break;
                case "MM": month = int.Parse(v, CultureInfo.InvariantCulture); break;
                case "MMM": month = Array.FindIndex(Months, x => x.Equals(v, StringComparison.OrdinalIgnoreCase)) + 1; break;
            }
        }
        if (year is null || month is null or < 1 or > 12) return null;
        return (year.Value, month.Value);
    }

    public string Format(int year, int month)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < Pattern.Length)
        {
            if (Starts("yyyy")) { sb.Append(year.ToString("0000", CultureInfo.InvariantCulture)); i += 4; }
            else if (Starts("MMM")) { sb.Append(Months[month - 1]); i += 3; }
            else if (Starts("MM")) { sb.Append(month.ToString("00", CultureInfo.InvariantCulture)); i += 2; }
            else if (Starts("yy")) { sb.Append((year % 100).ToString("00", CultureInfo.InvariantCulture)); i += 2; }
            else { sb.Append(Pattern[i]); i++; }
        }
        return sb.ToString();

        bool Starts(string token) => string.CompareOrdinal(Pattern, i, token, 0, token.Length) == 0;
    }

    /// <summary>
    /// Tabs to sync (month &gt;= start month, in month order) and the most recent tab (latest month; falls back to
    /// the rightmost tab when no name follows the pattern).
    /// </summary>
    public (List<SheetTab> InScope, SheetTab? MostRecent) Select(IReadOnlyList<SheetTab> tabs, DateTime start)
    {
        var startKey = start.Year * 12 + start.Month - 1;
        var parsed = tabs.Select(t => (Tab: t, Ym: Parse(t.Name))).Where(x => x.Ym is not null)
            .Select(x => (x.Tab, Key: x.Ym!.Value.Year * 12 + x.Ym.Value.Month - 1))
            .ToList();
        var inScope = parsed.Where(x => x.Key >= startKey).OrderBy(x => x.Key).Select(x => x.Tab).ToList();
        var mostRecent = parsed.Count > 0
            ? parsed.OrderByDescending(x => x.Key).ThenByDescending(x => x.Tab.Index).First().Tab
            : tabs.OrderByDescending(t => t.Index).FirstOrDefault();
        return (inScope, mostRecent);
    }
}
