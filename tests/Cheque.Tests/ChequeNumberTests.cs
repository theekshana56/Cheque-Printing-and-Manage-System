using System;
using Cheque.Core;
using Dapper;
using Xunit;

// The Admin can give a cheque another number from the same book, like an invoice number in QuickBooks
public class ChequeNumberTests
{
    private static readonly DateTime Today = DateTime.Today;

    [Fact]
    public void A_new_cheque_can_take_a_typed_number_and_the_skipped_numbers_are_used_next()
    {
        var x = TestEnv.Create();                                         // book 101 to 150
        var chosen = x.Cheques.CreateDraft(x.Book, x.Payee, 125050, Today, chequeNumber: 120);
        Assert.Equal(120, x.Cheques.Get(chosen)!.Number);

        Assert.Equal(101, x.Cheques.Get(x.NewDraft())!.Number);         // the skipped leaves come first
        Assert.Equal(102, x.Cheques.Get(x.NewDraft())!.Number);
    }

    [Fact]
    public void A_number_outside_the_book_or_already_used_is_refused()
    {
        var x = TestEnv.Create();
        var used = x.NewDraft();                                          // 101

        Assert.Contains("not in this cheque book", x.Cheques.NumberProblem(x.Book, 99));
        Assert.Contains("not in this cheque book", x.Cheques.NumberProblem(x.Book, 151));
        Assert.Contains("draft", x.Cheques.NumberProblem(x.Book, 101));
        Assert.Null(x.Cheques.NumberProblem(x.Book, 101, used));          // its own number is fine
        Assert.Null(x.Cheques.NumberProblem(x.Book, 130));

        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today, chequeNumber: 101));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today, chequeNumber: 200));
    }

    [Fact]
    public void A_draft_can_be_renumbered_and_its_old_number_is_free_again()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();                                            // 101
        x.Cheques.ChangeNumber(id, 125);
        Assert.Equal(125, x.Cheques.Get(id)!.Number);
        Assert.Equal(101, x.Cheques.Get(x.NewDraft())!.Number);

        using var c = x.Open();
        Assert.Equal("CHEQUE_NUMBER_CHANGED", c.ExecuteScalar<string>("SELECT action FROM audit_log WHERE action = 'CHEQUE_NUMBER_CHANGED'"));
    }

    [Fact]
    public void A_draft_sent_to_the_printer_keeps_its_number()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        x.Cheques.LogPrintSent(id, "Printer", null);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.ChangeNumber(id, 130));
        Assert.Equal(101, x.Cheques.Get(id)!.Number);

        // The database refuses it too
        using var c = x.Open();
        Assert.ThrowsAny<Exception>(() => c.Execute("UPDATE cheque SET cheque_number = 131 WHERE id = @id", new { id }));
    }
}
