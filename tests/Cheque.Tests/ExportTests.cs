using System.IO.Compression;
using Cheque.Core;
using Cheque.Data;
using Xunit;

public class ExportTests
{
    private static ExportTable Sample()
    {
        var t = new ExportTable { Title = "Test", Headers = new[] { "Name", "Amount", "Count" } };
        t.Rows.Add(new object?[] { "ABC, \"Traders\"", 1250.5m, 3 });
        t.Rows.Add(new object?[] { "=HYPERLINK(\"x\")", null, 0 });
        return t;
    }

    [Fact]
    public void Csv_quotes_commas_and_defuses_formulas()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv");
        TableExport.Save(p, Sample());
        var text = File.ReadAllText(p);

        Assert.Contains("\"ABC, \"\"Traders\"\"\",1250.50,3", text);
        Assert.Contains("'=HYPERLINK", text);              // a leading ' so Excel does not run it
    }

    [Fact]
    public void Xlsx_round_trips_through_our_own_reader()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        TableExport.Save(p, Sample());

        var rows = TableReader.Read(p);
        Assert.Equal(3, rows.Count);
        Assert.Equal("Name", rows[0][0]);
        Assert.Equal("ABC, \"Traders\"", rows[1][0]);
        Assert.Equal("1250.5", rows[1][1]);
        Assert.Equal("=HYPERLINK(\"x\")", rows[2][0]);      // kept as plain text in a workbook
    }

    [Fact]
    public void An_xlsx_is_a_valid_zip_with_the_needed_parts()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        TableExport.Save(p, Sample());
        using var zip = ZipFile.OpenRead(p);
        foreach (var part in new[] { "[Content_Types].xml", "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/styles.xml" })
            Assert.NotNull(zip.GetEntry(part));
    }

    [Fact]
    public void An_unknown_file_type_is_refused()
        => Assert.Throws<InvalidOperationException>(() => TableExport.Save(Path.Combine(Path.GetTempPath(), "x.pdf"), Sample()));

    [Fact]
    public void Register_amounts_are_in_rupees_not_cents()
    {
        var t = ExportTables.Register(new[]
        {
            new ChequeFact { Number = 7, PayeeName = "ABC", AmountCents = 125050, Status = "PRINTED", ChequeDate = "2026-11-20" }
        });
        Assert.Equal("000007", t.Rows[0][0]);
        Assert.Equal(1250.50m, t.Rows[0][2]);
    }

    [Fact]
    public void The_viewer_lists_tables_and_reads_rows_but_refuses_unknown_names()
    {
        var x = TestEnv.Create();
        x.NewDraft();
        var v = new DatabaseViewerService(x.Open);

        Assert.Contains(v.Tables(), t => t.Name == "cheque" && t.Rows == 1);
        var table = v.Read("payee");
        Assert.Contains("name", table.Headers);
        Assert.Single(table.Rows);

        Assert.Throws<InvalidOperationException>(() => v.Read("cheque; DROP TABLE payee"));
        Assert.Single(v.Read("payee").Rows);                       // still there
    }

    [Fact]
    public void The_viewer_filter_narrows_rows()
    {
        var x = TestEnv.Create();
        x.Payees.Add(new Payee { Name = "Zeta Stores" });
        var v = new DatabaseViewerService(x.Open);
        Assert.Single(v.Read("payee", "zeta").Rows);
        Assert.Equal(2, v.Read("payee").Rows.Count);
    }
}
