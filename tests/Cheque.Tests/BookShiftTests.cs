using Cheque.Data;
using Dapper;
using Xunit;

public class BookShiftTests
{
    [Fact]
    public void A_new_book_has_no_shift()
    {
        var x = TestEnv.Create();
        Assert.Equal((0.0, 0.0), x.Templates.GetBookShift(x.Book));
    }

    [Fact]
    public void A_saved_shift_is_remembered_and_logged()
    {
        var x = TestEnv.Create();
        x.Templates.SaveBookShift(x.Book, 1.5, -0.5);
        Assert.Equal((1.5, -0.5), x.Templates.GetBookShift(x.Book));

        using var c = x.Open();
        var n = c.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'BOOK_ALIGNMENT_SET'");
        Assert.Equal(1, n);
        Assert.True(new AuditWriter(c).Verify().Ok);
    }

    [Fact]
    public void A_huge_shift_is_refused()
    {
        var x = TestEnv.Create();
        Assert.Throws<InvalidOperationException>(() => x.Templates.SaveBookShift(x.Book, 6, 0));
        Assert.Throws<InvalidOperationException>(() => x.Templates.SaveBookShift(x.Book, double.NaN, 0));
    }

    [Fact]
    public void A_missing_book_is_refused()
    {
        var x = TestEnv.Create();
        Assert.Throws<InvalidOperationException>(() => x.Templates.SaveBookShift(99999, 1, 1));
    }
}
