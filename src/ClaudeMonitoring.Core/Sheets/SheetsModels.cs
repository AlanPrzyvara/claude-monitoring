using System.Text.Json.Serialization;

namespace ClaudeMonitoring.Core.Sheets;

/// <summary>Row types in the sheet: blue = normal, red = extra; red + "noturno" / "fds" / "noturno fds" in column E = night / weekend / weekend night extra.</summary>
public static class SheetRowTypes
{
    public const string Normal = "normal";
    public const string Extra = "extra";
    public const string ExtraNoturno = "extra_noturno";
    public const string ExtraFds = "extra_fds";
    public const string ExtraNoturnoFds = "extra_noturno_fds";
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

    /// <summary>The script can tag rows in batches (Advanced Service "Google Sheets API" enabled); false for older scripts.</summary>
    public bool FastTagging { get; set; }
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

    /// <summary>All tab names (cheap), so a new month tab is noticed without a separate "info" call. Null on old scripts.</summary>
    public List<SheetTab>? Tabs { get; set; }

    /// <summary>Header check and default project of the target tab asked for. Null on old scripts.</summary>
    public SheetTab? Target { get; set; }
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
    /// <param name="light">names only (the sync); false = header check and default project of every tab (slow)</param>
    Task<SheetsInfo> InfoAsync(bool light, CancellationToken ct);

    /// <param name="target">tab whose header check and default project come back in <see cref="SheetsList.Target"/></param>
    Task<SheetsList> ListAsync(IReadOnlyList<string> tabs, string? target, CancellationToken ct);
    Task<SheetsApplied> ApplyAsync(IReadOnlyList<SheetOp> ops, CancellationToken ct);
}

public class SheetsRemoteException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The script is still working on a previous call (it holds the spreadsheet lock): try again shortly.</summary>
public sealed class SheetsBusyException() : SheetsRemoteException("A planilha ainda está processando a sincronização anterior.");

/// <summary>The request never reached Google (no network, DNS, timeout): changes simply wait for the next sync.</summary>
public sealed class SheetsOfflineException(string message, Exception? inner = null) : SheetsRemoteException(message, inner);
