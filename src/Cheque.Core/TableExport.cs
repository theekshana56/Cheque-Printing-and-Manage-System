using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Security;

namespace Cheque.Core;

// A simple table: titles and rows. Cells may be text, whole numbers, decimals, or null.
public class ExportTable
{
    public string Title { get; set; } = "Sheet1";
    public string[] Headers { get; set; } = Array.Empty<string>();
    public List<object?[]> Rows { get; } = new();
}

// Saves an ExportTable as an Excel workbook (.xlsx) or a CSV file, chosen by the file name. No extra software needed.
public static class TableExport
{
    public static void Save(string path, ExportTable table)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".xlsx") WriteXlsx(path, table);
        else if (ext == ".csv") WriteCsv(path, table);
        else throw new InvalidOperationException("Please save as .xlsx (Excel) or .csv.");
    }

    // ---------- CSV ----------

    public static void WriteCsv(string path, ExportTable t)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", t.Headers.Select(CsvCell))).Append("\r\n");
        foreach (var r in t.Rows)
            sb.Append(string.Join(",", r.Select(CsvCell))).Append("\r\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));        // BOM so Excel reads Sinhala/Tamil names
    }

    private static string CsvCell(object? v)
    {
        var s = v switch
        {
            null => "",
            decimal d => d.ToString("0.00", CultureInfo.InvariantCulture),
            double d => d.ToString(CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString() ?? ""
        };
        // A text cell that starts like a formula could run when opened in Excel: defuse it
        if (v is string && s.Length > 0 && "=+-@\t\r".Contains(s[0]) && !IsNumber(s)) s = "'" + s;
        if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0) s = "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    private static bool IsNumber(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    // ---------- XLSX ----------

    public static void WriteXlsx(string path, ExportTable t)
    {
        if (File.Exists(path)) File.Delete(path);
        using var fs = new FileStream(path, FileMode.CreateNew);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        void Add(string name, string xml)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            w.Write(xml);
        }

        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";

        Add("[Content_Types].xml", head +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
            "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
            "</Types>");

        Add("_rels/.rels", head +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
            "</Relationships>");

        Add("xl/workbook.xml", head +
            $"<workbook xmlns=\"{main}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
            $"<sheets><sheet name=\"{Esc(SheetName(t.Title))}\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");

        Add("xl/_rels/workbook.xml.rels", head +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
            "</Relationships>");

        // style 0 normal, 1 bold header, 2 money (#,##0.00)
        Add("xl/styles.xml", head +
            $"<styleSheet xmlns=\"{main}\">" +
            "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
            "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
            "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"3\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "</cellXfs></styleSheet>");

        // column widths from the longest cell (capped)
        var cols = t.Headers.Length;
        var widths = new double[cols];
        for (int c = 0; c < cols; c++)
        {
            var longest = t.Headers[c].Length;
            foreach (var r in t.Rows.Take(500))
                if (c < r.Length && r[c] != null) longest = Math.Max(longest, Math.Min(60, (r[c]!.ToString() ?? "").Length));
            widths[c] = Math.Min(60, Math.Max(8, longest + 2));
        }

        var sb = new StringBuilder();
        sb.Append(head).Append($"<worksheet xmlns=\"{main}\">");
        sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
        sb.Append("<cols>");
        for (int c = 0; c < cols; c++)
            sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{widths[c].ToString(CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");
        sb.Append("</cols><sheetData>");

        sb.Append("<row r=\"1\">");
        for (int c = 0; c < cols; c++) sb.Append(TextCell(c, 1, t.Headers[c], 1));
        sb.Append("</row>");

        int rowNo = 2;
        foreach (var r in t.Rows)
        {
            sb.Append($"<row r=\"{rowNo}\">");
            for (int c = 0; c < r.Length && c < cols; c++)
            {
                var v = r[c];
                switch (v)
                {
                    case null: break;
                    case decimal d: sb.Append($"<c r=\"{Ref(c, rowNo)}\" s=\"2\"><v>{d.ToString(CultureInfo.InvariantCulture)}</v></c>"); break;
                    case double d: sb.Append($"<c r=\"{Ref(c, rowNo)}\"><v>{d.ToString("R", CultureInfo.InvariantCulture)}</v></c>"); break;
                    case int or long or short or byte:
                        sb.Append($"<c r=\"{Ref(c, rowNo)}\"><v>{Convert.ToInt64(v, CultureInfo.InvariantCulture)}</v></c>"); break;
                    default: sb.Append(TextCell(c, rowNo, v.ToString() ?? "", 0)); break;
                }
            }
            sb.Append("</row>");
            rowNo++;
        }
        sb.Append("</sheetData></worksheet>");
        Add("xl/worksheets/sheet1.xml", sb.ToString());
    }

    private static string TextCell(int col, int row, string text, int style)
        => $"<c r=\"{Ref(col, row)}\" t=\"inlineStr\"{(style == 0 ? "" : $" s=\"{style}\"")}><is><t xml:space=\"preserve\">{Esc(text)}</t></is></c>";

    private static string Ref(int col, int row)
    {
        var letters = "";
        for (int c = col + 1; c > 0; c = (c - 1) / 26) letters = (char)('A' + (c - 1) % 26) + letters;
        return letters + row;
    }

    private static string Esc(string s)
    {
        var clean = new string(s.Where(ch => ch == '\t' || ch == '\n' || ch == '\r' || ch >= ' ').ToArray());
        return SecurityElement.Escape(clean) ?? "";
    }

    private static string SheetName(string s)
    {
        var bad = new[] { '[', ']', ':', '*', '?', '/', '\\' };
        var n = new string(s.Where(c => !bad.Contains(c)).ToArray()).Trim();
        if (n.Length == 0) n = "Sheet1";
        return n.Length > 31 ? n.Substring(0, 31) : n;
    }
}

// Turns the screens' data into export tables
public static class ExportTables
{
    private static decimal Rs(long cents) => cents / 100m;

    public static ExportTable Register(IEnumerable<ChequeFact> facts)
    {
        var t = new ExportTable
        {
            Title = "Cheque register",
            Headers = new[] { "Cheque no.", "Payee", "Amount", "Cheque date", "Status", "Printed at", "Voided at", "Void reason", "Created by", "Created at" }
        };
        foreach (var c in facts)
            t.Rows.Add(new object?[]
            {
                c.NumberText, c.PayeeName ?? "", c.AmountCents > 0 ? Rs(c.AmountCents) : null, c.ChequeDate ?? "",
                c.StatusText, c.PrintedAt?.ToString("yyyy-MM-dd HH:mm") ?? "", c.VoidedAt?.ToString("yyyy-MM-dd HH:mm") ?? "",
                c.VoidReason ?? "", c.CreatedBy ?? "", c.CreatedAt?.ToString("yyyy-MM-dd HH:mm") ?? ""
            });
        return t;
    }

    public static ExportTable Flags(IEnumerable<Flag> flags)
    {
        var t = new ExportTable { Title = "Unusual activity", Headers = new[] { "What", "Details" } };
        foreach (var f in flags) t.Rows.Add(new object?[] { f.Title, f.Detail });
        return t;
    }

    public static ExportTable Log(IEnumerable<ActivityEntry> entries)
    {
        var t = new ExportTable { Title = "Activity log", Headers = new[] { "No.", "When", "Who", "PC", "What happened", "Risky" } };
        foreach (var e in entries)
            t.Rows.Add(new object?[] { e.Id, e.When.ToString("yyyy-MM-dd HH:mm:ss"), e.Who, e.Pc, e.Sentence, e.IsRisky ? "Yes" : "" });
        return t;
    }

    public static ExportTable Payees(IEnumerable<Payee> payees)
    {
        var t = new ExportTable { Title = "Payees", Headers = new[] { "Name", "Contact", "Notes", "Status" } };
        foreach (var p in payees) t.Rows.Add(new object?[] { p.Name, p.Contact ?? "", p.Notes ?? "", p.Status });
        return t;
    }
}
