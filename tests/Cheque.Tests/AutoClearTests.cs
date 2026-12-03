using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class AutoClearTests
{
    private static (TestEnv X, long Id) PrintedOn(DateTime date, bool turnOn = true)
    {
        var x = TestEnv.Create();
        if (turnOn) new SettingsService(x.Open, "admin").SaveAutoClearDays(3);
        var id = x.Cheques.CreateDraft(x.Book, x.Payee, 50000, date);
        x.Cheques.MarkPrinted(id, "Test printer", null);
        return (x, id);
    }

    [Fact]
    public void Working_days_skip_the_weekend()
    {
        Assert.Equal(new DateTime(2026, 12, 9), ChequeRules.AutoClearDay(new DateTime(2026, 12, 4), 3));   // Fri -> Wed
        Assert.Equal(new DateTime(2026, 12, 4), ChequeRules.AutoClearDay(new DateTime(2026, 12, 1), 3));   // Tue -> Fri
    }

    [Fact]
    public void Nothing_is_cleared_automatically_until_the_Admin_turns_it_on()
    {
        var (x, id) = PrintedOn(DateTime.Today.AddDays(-10), turnOn: false);
        Assert.Equal(0, x.Cheques.AutoClear());
        Assert.True(x.Cheques.Get(id)!.IsWaiting);
    }

    [Fact]
    public void A_printed_cheque_is_taken_as_cleared_once_after_the_working_days()
    {
        var date = DateTime.Today.AddDays(-10);
        var (x, id) = PrintedOn(date);

        Assert.Equal(1, x.Cheques.AutoClear());
        Assert.Equal(0, x.Cheques.AutoClear());              // only once, also when several PCs run it

        var c = x.Cheques.Get(id)!;
        Assert.True(c.IsAutoCleared);
        Assert.Equal("Cleared (auto)", c.StatusText);
        Assert.Equal(ChequeRules.AutoClearDay(date, 3).ToString("yyyy-MM-dd"), c.ClearDate);
        Assert.Single(x.Cheques.List("auto", null));
        Assert.Single(x.Cheques.Find(new ChequeQuery { BankStatus = "AUTO" }));

        using var conn = x.Open();
        Assert.Equal(1, conn.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'CHEQUE_AUTO_CLEARED'"));
        Assert.True(new AuditWriter(conn).Verify().Ok);
    }

    [Fact]
    public void A_cheque_that_is_too_new_or_too_old_is_left_waiting()
    {
        var (x, fresh) = PrintedOn(DateTime.Today);
        var old = x.Cheques.CreateDraft(x.Book, x.Payee, 1000, DateTime.Today.AddDays(-80));
        x.Cheques.MarkPrinted(old, null, null);

        Assert.Equal(0, x.Cheques.AutoClear());
        Assert.True(x.Cheques.Get(fresh)!.IsWaiting);
        Assert.True(x.Cheques.Get(old)!.IsWaiting);
    }

    [Fact]
    public void Not_paid_yet_puts_it_back_and_it_is_never_cleared_automatically_again()
    {
        var (x, id) = PrintedOn(DateTime.Today.AddDays(-10));
        x.Cheques.AutoClear();
        x.Cheques.UndoBankStatus(id);

        var c = x.Cheques.Get(id)!;
        Assert.True(c.IsWaiting);
        Assert.True(c.AutoClearOff);
        Assert.Equal(0, x.Cheques.AutoClear());
    }

    [Fact]
    public void An_automatic_clearing_can_be_confirmed_or_turned_into_returned()
    {
        var (x, id) = PrintedOn(DateTime.Today.AddDays(-10));
        x.Cheques.AutoClear();
        x.Cheques.MarkCleared(new[] { id }, DateTime.Today, "Statement");
        var c = x.Cheques.Get(id)!;
        Assert.True(c.IsConfirmedCleared);
        Assert.Equal("Cleared", c.StatusText);

        var (y, other) = PrintedOn(DateTime.Today.AddDays(-10));
        y.Cheques.AutoClear();
        y.Cheques.MarkReturned(other, DateTime.Today, "FUNDS", null);
        var r = y.Cheques.Get(other)!;
        Assert.True(r.IsReturned);
        Assert.False(r.ClearAuto);
    }

    [Fact]
    public void Bank_words_in_the_search_filter_the_list()
    {
        Assert.Equal(("abc traders", "RETURNED"), ChequeService.SplitBankWords("returned abc traders"));
        Assert.Equal(("abc", (string?)null), ChequeService.SplitBankWords("abc"));

        var (x, id) = PrintedOn(DateTime.Today.AddDays(-2), turnOn: false);
        Assert.Single(x.Cheques.List("waiting abc", null));
        Assert.Empty(x.Cheques.List("returned", null));
        x.Cheques.MarkReturned(id, DateTime.Today, "FUNDS", null);
        Assert.Single(x.Cheques.List("returned abc", null));
        Assert.Single(x.Cheques.Find(new ChequeQuery { BankStatus = "RETURNED", ReturnReason = "FUNDS" }));
        Assert.Empty(x.Cheques.Find(new ChequeQuery { BankStatus = "RETURNED", ReturnReason = "SIGNATURE" }));
    }
}
