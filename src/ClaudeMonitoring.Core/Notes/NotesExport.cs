using ClosedXML.Excel;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace ClaudeMonitoring.Core.Notes;

/// <summary>Exports the notes spreadsheet of a month (all rows or only extras) to XLSX and PDF.</summary>
public static class NotesExport
{
    private static readonly string[] Headers = ["Data", "Grupo", "Anotação", "Duração", "Tipo"];

    // ---------- XLSX ----------

    public static void ToXlsx(Stream output, IReadOnlyList<NoteLine> rows, int year, int month, bool onlyExtras)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(onlyExtras ? $"Extras {year:0000}-{month:00}" : $"Notas {year:0000}-{month:00}");
        for (var c = 0; c < Headers.Length; c++) ws.Cell(1, c + 1).Value = Headers[c];
        var header = ws.Range(1, 1, 1, Headers.Length);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#B9583A");
        header.Style.Border.BottomBorder = XLBorderStyleValues.Thin;

        var r = 2;
        foreach (var row in rows)
        {
            ws.Cell(r, 1).Value = NotesLogic.ParseDay(row.Date);
            ws.Cell(r, 1).Style.DateFormat.Format = "dd/mm/yyyy";
            ws.Cell(r, 2).Value = row.Group ?? "";
            ws.Cell(r, 3).Value = row.DisplayText;
            ws.Cell(r, 3).Style.Alignment.WrapText = true;
            if (row.DurationMinutes is { } m) ws.Cell(r, 4).Value = TimeSpan.FromMinutes(m);
            ws.Cell(r, 4).Style.NumberFormat.Format = "[h]:mm";
            ws.Cell(r, 5).Value = NoteSheet.ExtraLabel(row.Extra);
            if (row.Extra != ExtraType.Normal)
            {
                ws.Cell(r, 5).Style.Font.FontColor = row.Extra == ExtraType.Extra ? XLColor.FromHtml("#B9583A") : XLColor.FromHtml("#4B4FB8");
                ws.Cell(r, 5).Style.Font.Bold = true;
            }
            if (r % 2 == 1) ws.Range(r, 1, r, Headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F6F4F2");
            r++;
        }

        var last = Math.Max(2, r - 1);
        var dur = $"D2:D{last}";
        var type = $"E2:E{last}";
        var totals = new (string Label, string Formula)[]
        {
            ("Total", $"SUM({dur})"),
            ("Total Extra", $"SUMIF({type},\"Extra\",{dur})"),
            ("Total Extra noturno", $"SUMIF({type},\"Extra noturno\",{dur})"),
        };
        var t = r + 1;
        foreach (var (label, formula) in totals)
        {
            ws.Cell(t, 3).Value = label;
            ws.Cell(t, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            ws.Cell(t, 4).FormulaA1 = formula;
            ws.Cell(t, 4).Style.NumberFormat.Format = "[h]:mm";
            ws.Range(t, 3, t, 4).Style.Font.Bold = true;
            t++;
        }
        ws.Range(r + 1, 3, t - 1, 4).Style.Border.TopBorder = XLBorderStyleValues.Thin;

        ws.SheetView.FreezeRows(1);
        if (rows.Count > 0) ws.Range(1, 1, r - 1, Headers.Length).SetAutoFilter();
        // fit widths from content (deterministic; no font measuring)
        ws.Column(1).Width = 12;
        ws.Column(2).Width = Math.Clamp(rows.Select(x => (x.Group ?? "").Length).DefaultIfEmpty(0).Max() + 3, 10, 30);
        ws.Column(3).Width = Math.Clamp(rows.Select(x => x.DisplayText.Length).DefaultIfEmpty(0).Max() + 3, 24, 70);
        ws.Column(4).Width = 10;
        ws.Column(5).Width = 15;
        ws.PageSetup.PageOrientation = XLPageOrientation.Portrait;
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.FitToPages(1, 0);
        wb.SaveAs(output);
    }

    // ---------- PDF ----------

    private static readonly object FontGate = new();
    private static bool _fontsReady;

    private static void EnsureFonts()
    {
        lock (FontGate)
        {
            if (_fontsReady) return;
            try
            {
                GlobalFontSettings.FontResolver ??= new WindowsFontResolver();
            }
            catch (InvalidOperationException)
            {
                // already configured
            }
            _fontsReady = true;
        }
    }

    public static void ToPdf(Stream output, IReadOnlyList<NoteLine> rows, int year, int month, bool onlyExtras)
    {
        EnsureFonts();
        var doc = new Document();
        doc.Info.Title = (onlyExtras ? "Horas extras — " : "Notas — ") + NoteSheet.MonthTitle(year, month);
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Segoe UI";
        normal.Font.Size = 9;

        var section = doc.AddSection();
        section.PageSetup = doc.DefaultPageSetup.Clone();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(1.8);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(1.8);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.6);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.6);

        var title = section.AddParagraph(onlyExtras ? "Horas extras" : "Notas");
        title.Format.Font.Size = 18;
        title.Format.Font.Bold = true;
        title.Format.Font.Color = Color.FromRgb(0xB9, 0x58, 0x3A);
        var sub = section.AddParagraph(Capitalize(NoteSheet.MonthTitle(year, month)) + " · Claude Monitoring");
        sub.Format.Font.Size = 10;
        sub.Format.Font.Color = Color.FromRgb(0x66, 0x66, 0x70);
        sub.Format.SpaceAfter = Unit.FromCentimeter(0.5);

        var table = section.AddTable();
        table.Borders.Bottom.Width = 0.25;
        table.Borders.Bottom.Color = Color.FromRgb(0xDD, 0xDD, 0xDD);
        table.Rows.LeftIndent = 0;
        double[] widths = [2.2, 3.2, 8.0, 1.8, 2.6];
        foreach (var w in widths)
        {
            var col = table.AddColumn(Unit.FromCentimeter(w));
            col.Format.Alignment = ParagraphAlignment.Left;
        }
        table.Columns[3].Format.Alignment = ParagraphAlignment.Right;

        var head = table.AddRow();
        head.HeadingFormat = true;
        head.Shading.Color = Color.FromRgb(0xB9, 0x58, 0x3A);
        head.Format.Font.Bold = true;
        head.Format.Font.Color = Colors.White;
        head.TopPadding = 3;
        head.BottomPadding = 3;
        for (var i = 0; i < Headers.Length; i++) head.Cells[i].AddParagraph(Headers[i]);

        var n = 0;
        foreach (var r in rows)
        {
            var row = table.AddRow();
            row.TopPadding = 2;
            row.BottomPadding = 2;
            if (n++ % 2 == 1) row.Shading.Color = Color.FromRgb(0xF6, 0xF4, 0xF2);
            row.Cells[0].AddParagraph(NotesLogic.ParseDay(r.Date).ToString("dd/MM/yyyy", NoteSheet.PtBr));
            row.Cells[1].AddParagraph(r.Group ?? "");
            row.Cells[2].AddParagraph(r.DisplayText);
            row.Cells[3].AddParagraph(NoteDurations.Format(r.DurationMinutes));
            var type = row.Cells[4].AddParagraph(NoteSheet.ExtraLabel(r.Extra));
            if (r.Extra != ExtraType.Normal)
            {
                type.Format.Font.Bold = true;
                type.Format.Font.Color = r.Extra == ExtraType.Extra ? Color.FromRgb(0xB9, 0x58, 0x3A) : Color.FromRgb(0x4B, 0x4F, 0xB8);
            }
        }
        if (rows.Count == 0)
        {
            var empty = table.AddRow();
            empty.Cells[0].MergeRight = 4;
            empty.Cells[0].AddParagraph("Nenhuma anotação neste período.");
        }

        var totals = NoteSheet.Totals(rows);
        var summary = section.AddTable();
        summary.Rows.LeftIndent = Unit.FromCentimeter(10.2);
        summary.AddColumn(Unit.FromCentimeter(4.2));
        summary.AddColumn(Unit.FromCentimeter(3.4)).Format.Alignment = ParagraphAlignment.Right;
        summary.Format.SpaceBefore = Unit.FromCentimeter(0.4);
        foreach (var (label, minutes) in new[] { ("Total", totals.TotalMinutes), ("Total Extra", totals.ExtraMinutes), ("Total Extra noturno", totals.NightMinutes) })
        {
            var row = summary.AddRow();
            row.TopPadding = 3;
            row.Format.Font.Bold = true;
            row.Cells[0].AddParagraph(label);
            row.Cells[1].AddParagraph(NoteDurations.Format(minutes) is { Length: > 0 } f ? f : "00:00");
        }

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        renderer.PdfDocument.Save(output, false);
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], NoteSheet.PtBr) + s[1..];

    /// <summary>Resolves "Segoe UI" (and anything else, falling back to Arial) from %WINDIR%\Fonts.</summary>
    private sealed class WindowsFontResolver : IFontResolver
    {
        private static readonly string FontsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        {
            var segoe = familyName.StartsWith("Segoe", StringComparison.OrdinalIgnoreCase);
            var face = (segoe, bold, italic) switch
            {
                (true, true, true) => "segoeuiz.ttf",
                (true, true, false) => "segoeuib.ttf",
                (true, false, true) => "segoeuii.ttf",
                (true, false, false) => "segoeui.ttf",
                (false, true, true) => "arialbi.ttf",
                (false, true, false) => "arialbd.ttf",
                (false, false, true) => "ariali.ttf",
                _ => "arial.ttf",
            };
            if (!File.Exists(Path.Combine(FontsDir, face))) face = bold ? "arialbd.ttf" : "arial.ttf";
            return new FontResolverInfo(face);
        }

        public byte[]? GetFont(string faceName)
        {
            var path = Path.Combine(FontsDir, faceName);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
    }
}
