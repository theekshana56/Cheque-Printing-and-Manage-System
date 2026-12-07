using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class ChequeAttachmentTests
{
    private static readonly byte[] Pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 a small invoice");

    [Fact]
    public void A_new_cheque_keeps_its_invoice_number_and_memo_and_can_be_found_by_them()
    {
        var x = TestEnv.Create();
        var id = x.Cheques.CreateDraft(x.Book, x.Payee, 50000, DateTime.Today, "  INV-4521 ", "October rent");
        var c = x.Cheques.Get(id)!;
        Assert.Equal("INV-4521", c.InvoiceRef);
        Assert.Equal("October rent", c.Memo);
        Assert.Contains("Inv. INV-4521", c.PaysForText);
        Assert.Single(x.Cheques.List("4521", null));
        Assert.Single(x.Cheques.Find(new ChequeQuery { Invoice = "rent" }));
    }

    [Fact]
    public void A_cheque_keeps_its_purchase_order_number_and_can_update_or_clear_it()
    {
        var x = TestEnv.Create();
        var id = x.Cheques.CreateDraft(x.Book, x.Payee, 50000, DateTime.Today, "INV-1", "Materials", poNumber: "PO-4521");

        Assert.Equal("PO-4521", x.Cheques.Get(id)!.PoNumber);
        Assert.Contains("P.O. PO-4521", x.Cheques.Get(id)!.PaysForText);
        Assert.Single(x.Cheques.List("PO-4521", null));
        Assert.Single(x.Cheques.Find(new ChequeQuery { Invoice = "PO-4521" }));

        x.Cheques.SaveDetails(id, "INV-2", "Materials", "PO-9001");
        Assert.Equal("PO-9001", x.Cheques.Get(id)!.PoNumber);
        x.Cheques.SaveDetails(id, "INV-2", "Materials", null);
        Assert.Null(x.Cheques.Get(id)!.PoNumber);
    }

    [Fact]
    public void Files_are_attached_opened_and_counted()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        var fileId = x.Cheques.AddAttachment(id, @"C:\Scans\invoice 4521.pdf", Pdf);

        var files = x.Cheques.Attachments(id);
        Assert.Single(files);
        Assert.Equal("invoice 4521.pdf", files[0].FileName);
        Assert.Equal(Pdf, x.Cheques.AttachmentContent(fileId));
        Assert.Equal(1, x.Cheques.Get(id)!.AttachmentCount);

        using var conn = x.Open();
        Assert.Equal(1, conn.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'CHEQUE_FILE_ADDED'"));
        Assert.True(new AuditWriter(conn).Verify().Ok);
    }

    [Fact]
    public void Programs_and_files_that_are_too_large_are_refused()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        Assert.Throws<InvalidOperationException>(() => x.Cheques.AddAttachment(id, "setup.exe", Pdf));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.AddAttachment(id, "invoice.pdf", new byte[] { (byte)'M', (byte)'Z', 1, 2 }));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.AddAttachment(id, "big.pdf", new byte[AttachmentRules.MaxBytes + 1]));
        Assert.Empty(x.Cheques.Attachments(id));
    }

    [Fact]
    public void After_printing_files_stay_but_more_can_be_added_and_the_invoice_corrected()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        var first = x.Cheques.AddAttachment(id, "quote.pdf", Pdf);
        x.Cheques.MarkPrinted(id, "Test printer", null);

        Assert.Throws<InvalidOperationException>(() => x.Cheques.RemoveAttachment(first));
        using (var conn = x.Open())       // the database refuses it too
            Assert.ThrowsAny<Exception>(() => conn.Execute("DELETE FROM cheque_attachment WHERE id = @first", new { first }));

        x.Cheques.AddAttachment(id, "invoice.jpg", Pdf);
        x.Cheques.SaveDetails(id, "INV-9", null);
        var c = x.Cheques.Get(id)!;
        Assert.Equal(2, c.AttachmentCount);
        Assert.Equal("INV-9", c.InvoiceRef);
    }

    [Fact]
    public void A_draft_can_lose_a_file_and_a_deleted_draft_takes_its_files_with_it()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        var a = x.Cheques.AddAttachment(id, "a.pdf", Pdf);
        x.Cheques.AddAttachment(id, "b.pdf", Pdf);
        x.Cheques.RemoveAttachment(a);
        Assert.Single(x.Cheques.Attachments(id));

        x.Cheques.DeleteDraft(id);
        using var conn = x.Open();
        Assert.Equal(0, conn.ExecuteScalar<long>("SELECT COUNT(*) FROM cheque_attachment"));
    }

    [Fact]
    public void A_void_cheque_keeps_what_it_had()
    {
        var x = TestEnv.Create();
        var id = x.Cheques.CreateDraft(x.Book, x.Payee, 1000, DateTime.Today, "INV-1", null, poNumber: "PO-1");
        x.Cheques.AddAttachment(id, "a.pdf", Pdf);
        x.Cheques.Void(id, "MISPRINT", null);

        Assert.Throws<InvalidOperationException>(() => x.Cheques.AddAttachment(id, "b.pdf", Pdf));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.SaveDetails(id, "INV-2", null));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.SaveDetails(id, "INV-1", null, "PO-2"));
        x.Cheques.SaveDetails(id, "INV-1", null);        // nothing changed: fine
        Assert.Equal("INV-1", x.Cheques.Get(id)!.InvoiceRef);
        Assert.Equal("PO-1", x.Cheques.Get(id)!.PoNumber);
    }
}
