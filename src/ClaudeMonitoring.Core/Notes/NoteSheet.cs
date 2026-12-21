using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClaudeMonitoring.Core.Notes;

/// <summary>Duration text for the spreadsheet: "2:30", "02:30", "150" (minutes), "1h30", "45min" → minutes; output "hh:mm".</summary>
public static partial class NoteDurations
{
    public const int MaxMinutes = 999 * 60 + 59;

    [GeneratedRegex(@"^(\d{1,3}):([0-5]?\d)$")]
    private static partial Regex Clock();

    [GeneratedRegex(@"^(\d{1,3})\s*h\s*(?:(\d{1,2})\s*(?:m|min)?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Hours();

    [GeneratedRegex(@"^(\d{1,5})\s*(?:m|min)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Minutes();

    /// <summary>Empty text → true with null. Invalid → false.</summary>
    public static bool TryParse(string? text, out int? minutes)
    {
        minutes = null;
        var t = (text ?? "").Trim();
        if (t.Length == 0) return true;
        int total;
        if (Clock().Match(t) is { Success: true } c)
        {
            total = int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(c.Groups[2].Value, CultureInfo.InvariantCulture);
        }
        else if (Hours().Match(t) is { Success: true } h)
        {
            var m = h.Groups[2].Success ? int.Parse(h.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            if (m > 59) return false;
            total = int.Parse(h.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + m;
        }
        else if (Minutes().Match(t) is { Success: true } mm)
        {
            total = int.Parse(mm.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        else
        {
            return false;
        }
        if (total > MaxMinutes) return false;
        minutes = total == 0 ? null : total;
        return true;
    }

    /// <summary>150 → "02:30"; null → "".</summary>
    public static string Format(int? minutes) =>
        minutes is { } m ? $"{m / 60:00}:{m % 60:00}" : "";
}

public sealed record NoteTotals(int TotalMinutes, int ExtraMinutes, int NightMinutes, int WeekendMinutes = 0, int WeekendNightMinutes = 0);

/// <summary>Rows and totals of the notes spreadsheet.</summary>
public static class NoteSheet
{
    public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string ExtraLabel(ExtraType t) => t switch
    {
        ExtraType.Extra => "Extra",
        ExtraType.ExtraNoturno => "Extra noturno",
        ExtraType.ExtraFds => "Extra FDS",
        ExtraType.ExtraNoturnoFds => "Extra noturno FDS",
        _ => "Normal",
    };

    /// <summary>Night types (FDS or not) share the indigo / moon look; the others the accent one.</summary>
    public static bool IsNight(ExtraType t) => t is ExtraType.ExtraNoturno or ExtraType.ExtraNoturnoFds;

    /// <summary>Label and minutes of each total row (Total, then one per extra type), for the exports and the totals bar.</summary>
    public static (string Label, ExtraType? Type, int Minutes)[] TotalRows(NoteTotals t) =>
    [
        ("Total", null, t.TotalMinutes),
        ("Total Extra", ExtraType.Extra, t.ExtraMinutes),
        ("Total Extra noturno", ExtraType.ExtraNoturno, t.NightMinutes),
        ("Total Extra FDS", ExtraType.ExtraFds, t.WeekendMinutes),
        ("Total Extra noturno FDS", ExtraType.ExtraNoturnoFds, t.WeekendNightMinutes),
    ];

    public static ExtraType Next(ExtraType t) => t switch
    {
        ExtraType.Normal => ExtraType.Extra,
        ExtraType.Extra or ExtraType.ExtraFds => ExtraType.ExtraNoturno,
        _ => ExtraType.Normal,
    };

    /// <summary>The type as it applies on <paramref name="day"/> ("yyyy-MM-dd"): weekend extras are FDS, weekday ones are not.</summary>
    public static ExtraType ForDate(ExtraType t, string day)
    {
        if (t == ExtraType.Normal || !DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return t;
        var weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        var night = IsNight(t);
        return weekend ? (night ? ExtraType.ExtraNoturnoFds : ExtraType.ExtraFds) : (night ? ExtraType.ExtraNoturno : ExtraType.Extra);
    }

    /// <summary>Checklist items and free notes with text (group titles become the "Grupo" column).</summary>
    public static List<NoteLine> Rows(IEnumerable<NoteLine> entries, bool onlyExtras = false) => entries
        .Where(e => e.Kind != NoteLineKind.Group && !string.IsNullOrWhiteSpace(e.Text))
        .Where(e => !onlyExtras || e.Extra != ExtraType.Normal)
        .OrderBy(e => e.Date, StringComparer.Ordinal).ThenBy(e => e.Order).ThenBy(e => e.Id)
        .ToList();

    /// <summary>
    /// Ids of the extras to export within the monthly limit: in sheet order, each whole note that still fits (bigger
    /// ones are skipped, smaller ones after them still go). Notes without a duration are left out. Limit 0 = no limit.
    /// </summary>
    public static HashSet<long> PreSelect(IEnumerable<NoteLine> rows, int limitMinutes)
    {
        var selected = new HashSet<long>();
        var left = limitMinutes;
        foreach (var r in rows)
        {
            if (r.Extra == ExtraType.Normal || r.DurationMinutes is not (> 0 and var m)) continue;
            if (limitMinutes > 0 && m > left) continue;
            left -= m;
            selected.Add(r.Id);
        }
        return selected;
    }

    public static NoteTotals Totals(IEnumerable<NoteLine> rows)
    {
        int total = 0, extra = 0, night = 0, weekend = 0, weekendNight = 0;
        foreach (var r in rows)
        {
            var m = r.DurationMinutes ?? 0;
            total += m;
            switch (r.Extra)
            {
                case ExtraType.Extra: extra += m; break;
                case ExtraType.ExtraNoturno: night += m; break;
                case ExtraType.ExtraFds: weekend += m; break;
                case ExtraType.ExtraNoturnoFds: weekendNight += m; break;
            }
        }
        return new NoteTotals(total, extra, night, weekend, weekendNight);
    }

    public static (DateTime From, DateTime ToExclusive) Month(int year, int month)
    {
        var from = new DateTime(year, month, 1);
        return (from, from.AddMonths(1));
    }

    /// <summary>"novembro de 2026".</summary>
    public static string MonthTitle(int year, int month) => new DateTime(year, month, 1).ToString("MMMM 'de' yyyy", PtBr);

    public static string FileName(int year, int month, bool onlyExtras, string extension) =>
        $"{(onlyExtras ? "extras" : "notas")}-{year:0000}-{month:00}.{extension}";

    /// <summary>Distinct groups (projects) of the rows, sorted, without empty ones.</summary>
    public static List<string> Projects(IEnumerable<NoteLine> rows) => rows
        .Select(r => r.Group?.Trim())
        .Where(g => !string.IsNullOrEmpty(g))
        .Distinct(StringComparer.CurrentCultureIgnoreCase)
        .Order(StringComparer.Create(PtBr, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace))
        .ToList()!;

    /// <summary>Rows matching the search text (note text or group; case- and accent-insensitive), type and project.</summary>
    public static List<NoteLine> Filter(IEnumerable<NoteLine> rows, NoteFilter filter)
    {
        var terms = Fold(filter.Search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var project = string.IsNullOrWhiteSpace(filter.Project) ? null : filter.Project.Trim();
        return rows.Where(r =>
        {
            if (filter.Extra is { } x && r.Extra != x) return false;
            if (filter.OnlyExtras && r.Extra == ExtraType.Normal) return false;
            if (project is not null && !string.Equals(Fold(r.Group ?? ""), Fold(project), StringComparison.Ordinal)) return false;
            if (terms.Length == 0) return true;
            var hay = Fold(r.DisplayText) + "\n" + Fold(r.Group ?? "");
            return terms.All(t => hay.Contains(t, StringComparison.Ordinal));
        }).ToList();
    }

    /// <summary>Lower case without accents ("Ação" → "acao"), whitespace collapsed to single spaces.</summary>
    public static string Fold(string text)
    {
        var d = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        var space = false;
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsWhiteSpace(c))
            {
                if (!space && sb.Length > 0) sb.Append(' ');
                space = true;
                continue;
            }
            space = false;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString().TrimEnd().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// The rows (already in sheet order) with a <see cref="NoteDayHeader"/> before each day's rows (month view).
    /// </summary>
    public static List<object> WithDayHeaders(IReadOnlyList<NoteLine> rows)
    {
        var items = new List<object>(rows.Count + 31);
        for (var i = 0; i < rows.Count;)
        {
            var day = rows[i].Date;
            var j = i;
            var minutes = 0;
            while (j < rows.Count && rows[j].Date == day)
            {
                minutes += rows[j].DurationMinutes ?? 0;
                j++;
            }
            items.Add(new NoteDayHeader(day, j - i, minutes));
            for (var k = i; k < j; k++) items.Add(rows[k]);
            i = j;
        }
        return items;
    }

    /// <summary>"Seg, 01/12 · 3 anotações · 05:30" (the duration is left out when no row has one).</summary>
    public static string DayHeaderLabel(NoteDayHeader h)
    {
        var date = NotesLogic.ParseDay(h.Day);
        var dow = date.ToString("ddd", PtBr).TrimEnd('.');
        dow = dow.Length == 0 ? dow : char.ToUpper(dow[0], PtBr) + dow[1..];
        var label = $"{dow}, {date:dd/MM} · {h.Count} {(h.Count == 1 ? "anotação" : "anotações")}";
        return h.Minutes > 0 ? label + " · " + NoteDurations.Format(h.Minutes) : label;
    }
}

/// <summary>Spreadsheet filter: free text, type (null = all; <paramref name="OnlyExtras"/> = every extra type) and project/group (null = all).</summary>
public sealed record NoteFilter(string? Search = null, ExtraType? Extra = null, string? Project = null, bool OnlyExtras = false)
{
    public static NoteFilter None { get; } = new();

    public bool IsEmpty => string.IsNullOrWhiteSpace(Search) && Extra is null && !OnlyExtras && string.IsNullOrWhiteSpace(Project);
}

/// <summary>Non-editable subtotal row above a day's rows in the month view.</summary>
public sealed record NoteDayHeader(string Day, int Count, int Minutes);
