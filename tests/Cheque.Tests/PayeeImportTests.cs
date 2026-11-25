using System.IO.Compression;
using System.Text;
using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class PayeeImportTests
{
    [Fact]
    public void Csv_with_titles_is_read_by_column_name()
    {
        var rows = TableReader.ReadCsv("Contact,Name,Notes\r\n0771234567,ABC Traders,Cement\r\n,\"Perera, K\",\r\n");
        var plan = PayeeImport.Parse(rows);

        Assert.True(plan.UsedHeader);
        Assert.Equal(2, plan.ToAdd.Count);
        Assert.Equal("ABC Traders", plan.ToAdd[0].Name);
        Assert.Equal("0771234567", plan.ToAdd[0].Contact);
        Assert.Equal("Cement", plan.ToAdd[0].Notes);
        Assert.Equal("Perera, K", plan.ToAdd[1].Name);
        Assert.Null(plan.ToAdd[1].Contact);
    }

    [Fact]
    public void Without_titles_the_columns_are_name_contact_notes()
    {
        var plan = PayeeImport.Parse(TableReader.ReadCsv("ABC Traders;0112223333;Paint\nXYZ  Stores\n"));
        Assert.False(plan.UsedHeader);
        Assert.Equal("XYZ Stores", plan.ToAdd[1].Name);       // extra spaces tidied
        Assert.Equal("Paint", plan.ToAdd[0].Notes);
    }

    [Fact]
    public void Blank_long_and_repeated_names_are_handled()
    {
        var rows = new List<string[]>
        {
            new[] { "Name" },
            new[] { "ABC" }, new[] { "abc" }, new[] { "  " }, new[] { new string('x', 121) }
        };
        var plan = PayeeImport.Parse(rows);
        Assert.Single(plan.ToAdd);
        Assert.Equal(1, plan.RepeatedInFile);
        Assert.Equal(2, plan.Problems.Count);
    }

    [Fact]
    public void An_xlsx_file_is_read()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        using (var fs = File.Create(path))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void Add(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Add("xl/sharedStrings.xml",
                "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                "<si><t>Name</t></si><si><t>Phone</t></si><si><t>ABC Traders</t></si></sst>");
            Add("xl/worksheets/sheet1.xml",
                "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"s\"><v>1</v></c></row>" +
                "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>2</v></c><c r=\"C2\"><v>771234567</v></c></row>" +
                "</sheetData></worksheet>");
        }

        var plan = PayeeImport.Parse(TableReader.Read(path));
        Assert.Single(plan.ToAdd);
        Assert.Equal("ABC Traders", plan.ToAdd[0].Name);
        Assert.Equal("771234567", plan.ToAdd[0].Contact);
    }

    [Fact]
    public void Old_xls_and_unknown_files_are_refused()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xls");
        File.WriteAllText(p, "x");
        Assert.Throws<InvalidOperationException>(() => TableReader.Read(p));
    }

    [Fact]
    public void Import_adds_new_skips_existing_and_logs()
    {
        var x = TestEnv.Create();            // already holds "ABC Traders"
        var result = x.Payees.Import(new[]
        {
            new Payee { Name = "abc traders" },
            new Payee { Name = "New Supplier", Contact = "0771111111" }
        }, "payees.xlsx");

        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.AlreadyExisted);
        Assert.Equal(2, x.Payees.Search("", true).Count);

        using var c = x.Open();
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'PAYEES_IMPORTED'"));
        Assert.True(new AuditWriter(c).Verify().Ok);
    }
}
