using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class PrintingTests
{
    [Fact]
    public void A_confirmed_print_marks_the_cheque_printed_records_it_and_freezes_it()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();

        x.Cheques.MarkPrinted(id, "Epson LQ-310", null);

        Assert.Equal("PRINTED", x.Cheques.Get(id)!.Status);

        using (var c = x.Open())
        {
            Assert.Equal("REAL", c.ExecuteScalar<string>("SELECT kind FROM cheque_print WHERE cheque_id = @id", new { id }));
            Assert.Equal("Epson LQ-310", c.ExecuteScalar<string>("SELECT printer_name FROM cheque_print WHERE cheque_id = @id", new { id }));
            Assert.Equal(Environment.MachineName, c.ExecuteScalar<string>("SELECT pc_name FROM cheque_print WHERE cheque_id = @id", new { id }));
            Assert.Equal("CHEQUE_PRINTED", c.ExecuteScalar<string>("SELECT action FROM audit_log ORDER BY id DESC LIMIT 1"));
            Assert.True(new AuditWriter(c).Verify().Ok);
        }

        Assert.Throws<InvalidOperationException>(() => x.Cheques.UpdateDraft(id, x.Payee, 999900, DateTime.Today));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.MarkPrinted(id, "Epson LQ-310", null));   // not twice

        var voided = x.NewDraft();
        x.Cheques.Void(voided, "WRONG_PAYEE", null);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.MarkPrinted(voided, null, null));
    }

    [Fact]
    public void A_test_print_is_recorded_but_the_cheque_stays_a_draft()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();

        x.Cheques.LogTestPrint(id, "Plain printer", null);

        Assert.Equal("DRAFT", x.Cheques.Get(id)!.Status);
        using (var c = x.Open())
            Assert.Equal("TEST", c.ExecuteScalar<string>("SELECT kind FROM cheque_print WHERE cheque_id = @id", new { id }));

        x.Cheques.MarkPrinted(id, "Epson LQ-310", null);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.LogTestPrint(id, null, null));   // printed cheques cannot be test-printed
    }
}