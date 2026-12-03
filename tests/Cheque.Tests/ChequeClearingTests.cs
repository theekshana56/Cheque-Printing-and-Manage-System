using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class ChequeClearingTests
{
    private static (TestEnv X, long Id) Printed(long cents = 50000)
    {
        var x = TestEnv.Create();
        var id = x.NewDraft(cents);
        x.Cheques.MarkPrinted(id, "Test printer", null);
        return (x, id);
    }

    [Fact]
    public void A_printed_cheque_can_be_marked_cleared_and_shows_in_the_cleared_list()
    {
        var (x, id) = Printed();
        Assert.Single(x.Cheques.List(null, "WAITING"));

        Assert.Equal(1, x.Cheques.MarkCleared(new[] { id }, DateTime.Today, "Statement 01"));

        var c = x.Cheques.Get(id)!;
        Assert.True(c.IsCleared);
        Assert.Equal("Cleared", c.StatusText);
        Assert.Equal(DateTime.Today.ToString("yyyy-MM-dd"), c.ClearDate);
        Assert.Empty(x.Cheques.List(null, "WAITING"));
        Assert.Single(x.Cheques.List(null, "CLEARED"));

        using var conn = x.Open();
        Assert.Equal(1, conn.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'CHEQUE_CLEARED'"));
        Assert.True(new AuditWriter(conn).Verify().Ok);
    }

    [Fact]
    public void Several_cheques_can_be_cleared_together()
    {
        var x = TestEnv.Create();
        var a = x.NewDraft(1000); x.Cheques.MarkPrinted(a, null, null);
        var b = x.NewDraft(2000); x.Cheques.MarkPrinted(b, null, null);
        Assert.Equal(2, x.Cheques.MarkCleared(new[] { a, b }, DateTime.Today, null));
        Assert.Equal(2, x.Cheques.List(null, "CLEARED").Count);
    }

    [Fact]
    public void A_draft_or_a_future_date_or_a_date_before_the_cheque_date_is_refused()
    {
        var x = TestEnv.Create();
        var draft = x.NewDraft();
        Assert.Throws<InvalidOperationException>(() => x.Cheques.MarkCleared(new[] { draft }, DateTime.Today, null));

        var (y, id) = Printed();
        Assert.Throws<InvalidOperationException>(() => y.Cheques.MarkCleared(new[] { id }, DateTime.Today.AddDays(1), null));
        Assert.Throws<InvalidOperationException>(() => y.Cheques.MarkCleared(new[] { id }, DateTime.Today.AddDays(-1), null));
        Assert.True(y.Cheques.Get(id)!.IsWaiting);
    }

    [Fact]
    public void A_returned_cheque_keeps_its_reason_and_can_then_be_voided()
    {
        var (x, id) = Printed();
        x.Cheques.MarkReturned(id, DateTime.Today, "FUNDS", null);
        var c = x.Cheques.Get(id)!;
        Assert.True(c.IsReturned);
        Assert.Contains("Insufficient funds", c.ReasonText);
        Assert.Single(x.Cheques.List(null, "RETURNED"));

        x.Cheques.Void(id, "CANCELLED", null);
        Assert.Single(x.Cheques.List(null, "RETURNED"));      // still listed as returned, now void
        Assert.Throws<InvalidOperationException>(() => x.Cheques.UndoBankStatus(id));
    }

    [Fact]
    public void A_cleared_cheque_cannot_be_voided_until_the_mark_is_undone()
    {
        var (x, id) = Printed();
        x.Cheques.MarkCleared(new[] { id }, DateTime.Today, null);
        Assert.ThrowsAny<Exception>(() => x.Cheques.Void(id, "CANCELLED", null));

        x.Cheques.UndoBankStatus(id);
        var c = x.Cheques.Get(id)!;
        Assert.True(c.IsWaiting);
        Assert.Null(c.ClearDate);

        using var conn = x.Open();
        Assert.Equal(1, conn.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'CHEQUE_BANK_MARK_UNDONE'"));
    }

    [Fact]
    public void Returned_needs_a_note_when_the_reason_is_other()
    {
        var (x, id) = Printed();
        Assert.ThrowsAny<Exception>(() => x.Cheques.MarkReturned(id, DateTime.Today, "OTHER", " "));
        x.Cheques.MarkReturned(id, DateTime.Today, "OTHER", "Bank said the cheque was damaged");
        Assert.True(x.Cheques.Get(id)!.IsReturned);
    }
}
