using Cheque.Mac.Printing;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace Cheque.Mac.Reports;

public record PdfCol(string Header, double Cm, bool Right = false);
public record PdfRow(string[] Cells, bool Risky = false);

public class PdfReport
{
    private readonly Document _doc = new();
    private readonly Section _section;

    public PdfReport(string company, string title, IEnumerable<string> info, string footerNote, bool landscape)
    {
        PdfFonts.Install();                  // Arial from the Mac's own fonts
        var normal = _doc.Styles["Normal"]!;
        normal.Font.Name = "Arial";
        normal.Font.Size = 9;

        _section = _doc.AddSection();
        _section.PageSetup.PageFormat = PageFormat.A4;
        _section.PageSetup.Orientation = landscape ? Orientation.Landscape : Orientation.Portrait;
        _section.PageSetup.LeftMargin = "1.5cm";
        _section.PageSetup.RightMargin = "1.5cm";
        _section.PageSetup.TopMargin = "1.5cm";
        _section.PageSetup.BottomMargin = "1.8cm";

        var c = _section.AddParagraph(company);
        c.Format.Font.Size = 15;
        c.Format.Font.Bold = true;

        var t = _section.AddParagraph(title);
        t.Format.Font.Size = 12;
        t.Format.SpaceAfter = "0.15cm";

        foreach (var line in info)
        {
            var p = _section.AddParagraph(line);
            p.Format.Font.Color = Colors.Gray;
        }

        var footer = _section.Footers.Primary.AddParagraph();
        footer.Format.Font.Size = 8;
        footer.Format.Font.Color = Colors.Gray;
        footer.Format.Alignment = ParagraphAlignment.Center;
        footer.AddText(footerNote + "     Page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();
    }

    public void Note(string text, bool warning = false)
    {
        var p = _section.AddParagraph(text);
        p.Format.SpaceBefore = "0.4cm";
        if (warning) p.Format.Font.Color = Color.FromRgb(0xB5, 0x47, 0x08);
    }

    public void Table(string? heading, IReadOnlyList<PdfCol> cols, IEnumerable<PdfRow> rows)
    {
        if (heading != null)
        {
            var h = _section.AddParagraph(heading);
            h.Format.Font.Size = 11;
            h.Format.Font.Bold = true;
            h.Format.SpaceBefore = "0.6cm";
            h.Format.SpaceAfter = "0.2cm";
            h.Format.KeepWithNext = true;
        }

        var table = _section.AddTable();
        table.Borders.Color = Colors.LightGray;
        table.Borders.Width = 0.25;
        table.TopPadding = 2;
        table.BottomPadding = 2;

        foreach (var col in cols)
        {
            var c = table.AddColumn(Unit.FromCentimeter(col.Cm));
            if (col.Right) c.Format.Alignment = ParagraphAlignment.Right;
        }

        var head = table.AddRow();
        head.HeadingFormat = true;
        head.Format.Font.Bold = true;
        head.Shading.Color = Color.FromRgb(0xEE, 0xF0, 0xF4);
        for (var i = 0; i < cols.Count; i++) head.Cells[i].AddParagraph(cols[i].Header);

        var any = false;
        foreach (var row in rows)
        {
            any = true;
            var r = table.AddRow();
            if (row.Risky) r.Shading.Color = Color.FromRgb(0xFF, 0xF1, 0xDB);
            for (var i = 0; i < cols.Count; i++) r.Cells[i].AddParagraph(i < row.Cells.Length ? row.Cells[i] : "");
        }

        if (!any)
        {
            var r = table.AddRow();
            r.Cells[0].MergeRight = cols.Count - 1;
            r.Cells[0].AddParagraph("Nothing to show.");
        }
    }

    public void Save(string path)
    {
        var renderer = new PdfDocumentRenderer { Document = _doc };
        renderer.RenderDocument();
        renderer.PdfDocument.Save(path);
    }
}