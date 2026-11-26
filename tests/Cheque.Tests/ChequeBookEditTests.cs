using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class ChequeBookEditTests
{
    [Fact]
    public void A_book_with_leaves_used_before_the_system_starts_at_the_first_unused_leaf()
    {
        var x = TestEnv.Create();
        var book = x.Banks.AddBook(x.Account, 1, 50, 6);        // 000001-000005 were written by hand

        var listed = x.Banks.ListBooks(x.Account, false).Single(b => b.Id == book);
        Assert.Equal(6, listed.NextNumber);
        Assert.Equal(45, listed.Left);
        Assert.Equal("000001 – 000005 used before this system", listed.EarlierText);
        Assert.Contains(x.Cheques.OpenBooks(), b => b.BookId == book && b.NextNumber == 6 && b.Left == 45);

        var id = x.Cheques.CreateDraft(book, x.Payee, 100_000, DateTime.Today);
        Assert.Equal(6, x.Cheques.Get(id)!.Number);
        var id2 = x.Cheques.CreateDraft(book, x.Payee, 100_000, DateTime.Today);
        Assert.Equal(7, x.Cheques.Get(id2)!.Number);

        // A start outside the book is refused
        Assert.Throws<InvalidOperationException>(() => x.Banks.AddBook(x.Account, 201, 250, 300));
        // Starting at the first number is the same as using the whole book
        var whole = x.Banks.AddBook(x.Account, 301, 350, 301);
        Assert.False(x.Banks.ListBooks(x.Account, false).Single(b => b.Id == whole).HasEarlierLeaves);
    }

    [Fact]
    public void A_book_can_be_corrected_but_must_still_hold_the_cheques_written_from_it()
    {
        var x = TestEnv.Create();                               // book 000101-000150
        x.NewDraft();                                           // cheque 000101

        Assert.Throws<InvalidOperationException>(() => x.Banks.UpdateBook(x.Book, 102, 150, null));
        x.Banks.UpdateBook(x.Book, 101, 160, null);             // a longer book is fine
        Assert.Equal(160, x.Banks.ListBooks(x.Account, false).Single().LastNumber);

        // Skip ahead: the next cheque follows the new start, not the old highest
        x.Banks.UpdateBook(x.Book, 101, 160, 110);
        Assert.Equal(110, x.Cheques.Get(x.NewDraft())!.Number);

        // A book without cheques can be changed freely, but not onto another book's numbers
        var spare = x.Banks.AddBook(x.Account, 201, 250);
        x.Banks.UpdateBook(spare, 1, 50, 6);
        Assert.Throws<InvalidOperationException>(() => x.Banks.UpdateBook(spare, 140, 190, null));

        using var c = x.Open();
        Assert.Equal("CHEQUE_BOOK_EDITED", c.ExecuteScalar<string>("SELECT action FROM audit_log ORDER BY id DESC LIMIT 1"));
        Assert.True(new AuditWriter(c).Verify().Ok);
        Assert.Contains(new ActivityLogService(x.Open).Query(null, true, null),
                        e => e.Sentence.StartsWith("Changed the numbers of cheque book"));
    }

    [Fact]
    public void Only_a_book_with_no_cheques_can_be_deleted()
    {
        var x = TestEnv.Create();
        x.NewDraft();
        Assert.Throws<InvalidOperationException>(() => x.Banks.DeleteBook(x.Book));

        var mistake = x.Banks.AddBook(x.Account, 501, 550);
        Assert.True(x.Banks.ListBooks(x.Account, false).Single(b => b.Id == mistake).CanDelete);
        x.Banks.DeleteBook(mistake);
        Assert.DoesNotContain(x.Banks.ListBooks(x.Account, true), b => b.Id == mistake);

        using var c = x.Open();
        Assert.Equal("CHEQUE_BOOK_DELETED", c.ExecuteScalar<string>("SELECT action FROM audit_log ORDER BY id DESC LIMIT 1"));
    }
}
