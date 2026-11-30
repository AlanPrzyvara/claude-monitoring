using System.Text.Json.Serialization;

namespace ClaudeMonitoring.Core.Sheets;

/// <summary>Row types in the sheet: blue = normal, red = extra, red + "noturno" in column E = night extra.</summary>
public static class SheetRowTypes
{
    public const string Normal = "normal";
    public const string Extra = "extra";
    public const string ExtraNoturno = "extra_noturno";
}

/// <summary>A data row as read by the Apps Script (date already inherited for normal rows without a date).</summary>
public sealed class SheetRow
{
    public string Id { get; set; } = "";
    public string Tab { get; set; } = "";
    public int RowIndex { get; set; }

    /// <summary>"yyyy-MM-dd".</summary>
    public string Date { get; set; } = "";
    public string Project { get; set; } = "";
    public string Text { get; set; } = "";
    public string Type { get; set; } = SheetRowTypes.Normal;
    public int? DurationMinutes { get; set; }
}

public sealed class SheetTab
{
    public string Name { get; set; } = "";
    public int Index { get; set; }
    public bool HeaderOk { get; set; }
    public string DefaultProject { get; set; } = "";
}

public sealed class SheetsInfo
{
    public string Title { get; set; } = "";
    public List<SheetTab> Tabs { get; set; } = [];
}

/// <summary>Batch operation for "apply": upsert (Id null = create in <see cref="Tab"/>) or delete.</summary>
public sealed class SheetOp
{
    public string Op { get; set; } = "upsert";

    /// <summary>Caller reference echoed back (the app entry id) to map created rows.</summary>
    public string? Ref { get; set; }
    public string? Id { get; set; }
    public string? Tab { get; set; }
    public string? Date { get; set; }
    public string? Project { get; set; }
    public string? Text { get; set; }
    public string? Type { get; set; }
    public int? DurationMinutes { get; set; }

    [JsonIgnore]
    public bool IsDelete => Op == "delete";
}

public sealed class SheetOpResult
{
    public string? Ref { get; set; }
    public string? Id { get; set; }
    public string? Tab { get; set; }
    public int RowIndex { get; set; }
    public bool Ok { get; set; } = true;
    public string? Error { get; set; }
}

/// <summary>"list" answer. <see cref="More"/>: the script ran out of time and left rows (not yet tagged with an id) for the next call.</summary>
public sealed class SheetsList
{
    public List<SheetRow> Rows { get; set; } = [];
    public bool More { get; set; }
}

/// <summary>"apply" answer. <see cref="More"/>: the script ran out of time; ops without a result were not applied.</summary>
public sealed class SheetsApplied
{
    public List<SheetOpResult> Results { get; set; } = [];
    public bool More { get; set; }
}

/// <summary>The spreadsheet as seen by the sync engine (Apps Script Web App, or a fake in tests).</summary>
public interface ISheetsRemote
{
    Task<SheetsInfo> InfoAsync(CancellationToken ct);
    Task<SheetsList> ListAsync(IReadOnlyList<string> tabs, CancellationToken ct);
    Task<SheetsApplied> ApplyAsync(IReadOnlyList<SheetOp> ops, CancellationToken ct);
}

public class SheetsRemoteException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The script is still working on a previous call (it holds the spreadsheet lock): try again shortly.</summary>
public sealed class SheetsBusyException() : SheetsRemoteException("A planilha ainda está processando a sincronização anterior.");
