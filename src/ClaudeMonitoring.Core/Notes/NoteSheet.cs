using System.Globalization;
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

public sealed record NoteTotals(int TotalMinutes, int ExtraMinutes, int NightMinutes);

/// <summary>Rows and totals of the notes spreadsheet.</summary>
public static class NoteSheet
{
    public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string ExtraLabel(ExtraType t) => t switch
    {
        ExtraType.Extra => "Extra",
        ExtraType.ExtraNoturno => "Extra noturno",
        _ => "Normal",
    };

    public static ExtraType Next(ExtraType t) => t switch
    {
        ExtraType.Normal => ExtraType.Extra,
        ExtraType.Extra => ExtraType.ExtraNoturno,
        _ => ExtraType.Normal,
    };

    /// <summary>Checklist items and free notes with text (group titles become the "Grupo" column).</summary>
    public static List<NoteLine> Rows(IEnumerable<NoteLine> entries, bool onlyExtras = false) => entries
        .Where(e => e.Kind != NoteLineKind.Group && !string.IsNullOrWhiteSpace(e.Text))
        .Where(e => !onlyExtras || e.Extra != ExtraType.Normal)
        .OrderBy(e => e.Date, StringComparer.Ordinal).ThenBy(e => e.Order).ThenBy(e => e.Id)
        .ToList();

    public static NoteTotals Totals(IEnumerable<NoteLine> rows)
    {
        int total = 0, extra = 0, night = 0;
        foreach (var r in rows)
        {
            var m = r.DurationMinutes ?? 0;
            total += m;
            if (r.Extra == ExtraType.Extra) extra += m;
            else if (r.Extra == ExtraType.ExtraNoturno) night += m;
        }
        return new NoteTotals(total, extra, night);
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
}
