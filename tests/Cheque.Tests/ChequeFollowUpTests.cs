using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class ChequeFollowUpTests
{
    private static int Notices(TestEnv x, string keyStart, bool openOnly = true)
    {
        using var c = x.Open();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM notification WHERE key LIKE @k" + (openOnly ? " AND resolved_at IS NULL" : ""),
                                    new { k = keyStart + "%" });
    }

    // ===== Approval of large cheques =====

    [Fact]
    public void A_large_cheque_from_an_accountant_needs_the_Admin_before_printing()
    {
        var x = TestEnv.Create();
        new SettingsService(x.Open, "admin").SaveApprovalLimit(100_000_00);
        var id = x.NewDraft(150_000_00);

        var c = x.Cheques.Get(id)!;
        Assert.True(c.NeedsApproval);
        Assert.Equal("Needs approval", c.StatusText);
        Assert.Equal(1, Notices(x, "approve|"));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.LogPrintSent(id, "p", null));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.MarkPrinted(id, "p", null));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.Approve(id));          // an accountant cannot approve

        new ChequeService(x.Open, "admin").Approve(id);
        Assert.False(x.Cheques.Get(id)!.NeedsApproval);
        Assert.Equal(0, Notices(x, "approve|"));
        x.Cheques.MarkPrinted(id, "p", null);
        Assert.Equal("PRINTED", x.Cheques.Get(id)!.Status);
    }

    [Fact]
    public void Changing_an_approved_cheque_needs_approval_again_and_small_ones_need_none()
    {
        var x = TestEnv.Create();
        new SettingsService(x.Open, "admin").SaveApprovalLimit(100_000_00);
        var small = x.NewDraft(1_000_00);
        Assert.False(x.Cheques.Get(small)!.NeedsApproval);

        var big = x.NewDraft(200_000_00);
        new ChequeService(x.Open, "admin").Approve(big);
        x.Cheques.UpdateDraft(big, x.Payee, 210_000_00, DateTime.Today);
        Assert.True(x.Cheques.Get(big)!.NeedsApproval);
    }

    [Fact]
    public void The_Admins_own_large_cheques_need_no_approval()
    {
        var x = TestEnv.Create();
        new SettingsService(x.Open, "admin").SaveApprovalLimit(100_000_00);
        var admin = new ChequeService(x.Open, "admin");
        var id = admin.CreateDraft(x.Book, x.Payee, 500_000_00, DateTime.Today);
        Assert.False(admin.Get(id)!.NeedsApproval);
        Assert.Equal(0, Notices(x, "approve|"));
    }

    // ===== Returned cheques =====

    [Fact]
    public void A_returned_cheque_gives_a_notice_and_can_be_replaced()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft(50_000);
        x.Cheques.MarkPrinted(id, "p", null);
        new ChequeService(x.Open, "admin").MarkReturned(id, DateTime.Today, "FUNDS", null);
        Assert.Equal(1, Notices(x, "returned|"));

        var replacement = x.NewDraft(50_000);
        x.Cheques.ReplaceReturned(id, replacement);

        var old = x.Cheques.Get(id)!;
        Assert.Equal("VOID", old.Status);
        Assert.Equal(replacement, old.ReplacedById);
        Assert.Equal(id, x.Cheques.Get(replacement)!.ReplacesId);
        Assert.Equal(0, Notices(x, "returned|"));
    }

    // ===== Stale cheques =====

    [Fact]
    public void A_cheque_not_cleared_after_5_months_gets_a_notice_until_it_is_dealt_with()
    {
        var x = TestEnv.Create();
        var id = x.Cheques.CreateDraft(x.Book, x.Payee, 10_000, DateTime.Today.AddDays(-160));
        x.Cheques.MarkPrinted(id, "p", null);
        Assert.True(x.Cheques.Get(id)!.IsStale);

        Assert.Equal(1, x.Cheques.RefreshFollowUps());
        Assert.Equal(0, x.Cheques.RefreshFollowUps());          // once only
        Assert.Equal(1, Notices(x, "stale|"));

        new ChequeService(x.Open, "admin").MarkCleared(new[] { id }, DateTime.Today, null);
        x.Cheques.RefreshFollowUps();
        Assert.Equal(0, Notices(x, "stale|"));
    }

    // ===== Bank statement =====

    [Fact]
    public void A_statement_is_read_and_matched_by_cheque_number_and_amount()
    {
        var x = TestEnv.Create();
        var paid = x.NewDraft(1_234_00);
        x.Cheques.MarkPrinted(paid, "p", null);
        var bounced = x.NewDraft(5_000_00);
        x.Cheques.MarkPrinted(bounced, "p", null);
        var p = x.Cheques.Get(paid)!;
        var b = x.Cheques.Get(bounced)!;
        var today = DateTime.Today.ToString("dd/MM/yyyy");

        var csv = "Sampath Bank statement\n" +
                  "Date,Description,Cheque No,Debit,Credit,Balance\n" +
                  $"{today},Opening balance,,,,100000.00\n" +
                  $"{today},CHQ PAID,{p.NumberText},\"1,234.00\",,98766.00\n" +
                  $"{today},INWARD CLG CHQ {b.NumberText},,\"5,000.00\",,93766.00\n" +
                  $"{today},CHQ RETURN INSUFF FUNDS {b.NumberText},,,\"5,000.00\",98766.00\n" +
                  $"{today},CHQ PAID,999999,100.00,,98666.00\n";
        var rows = TableReader.ReadCsv(csv);
        var map = StatementReader.Guess(rows);
        Assert.Equal(1, map.HeaderRow);
        var lines = StatementReader.Lines(rows, map);
        Assert.Equal(4, lines.Count);

        var matches = x.Cheques.MatchStatement(x.Account, lines);
        Assert.Contains(matches, m => m.Cheque?.Id == paid && m.Action == "CLEAR");
        Assert.Contains(matches, m => m.Cheque?.Id == bounced && m.Action == "RETURN");
        Assert.DoesNotContain(matches, m => m.Cheque?.Id == bounced && m.Action == "CLEAR");     // paid, then reversed
        Assert.Contains(matches, m => m.Line.ChequeNumber == 999999 && m.Action == "");

        var (cleared, returned) = new ChequeService(x.Open, "admin").ApplyStatement(matches, "statement.csv");
        Assert.Equal((1, 1), (cleared, returned));
        Assert.True(x.Cheques.Get(paid)!.IsCleared);
        Assert.True(x.Cheques.Get(bounced)!.IsReturned);
    }

    [Theory]
    [InlineData("1,234.00", 123400, false)]
    [InlineData("(500.00)", 50000, true)]
    [InlineData("-75.5", 7550, true)]
    [InlineData("LKR 2,000.00 DR", 200000, true)]
    public void Amounts_in_bank_formats_are_read(string text, long cents, bool negative)
    {
        Assert.True(StatementReader.TryAmount(text, out var c, out var n));
        Assert.Equal(cents, c);
        Assert.Equal(negative, n);
    }

    [Theory]
    [InlineData("31/12/2026", 2026, 12, 31)]
    [InlineData("2026-01-05", 2026, 1, 5)]
    [InlineData("05-Jan-2026", 2026, 1, 5)]
    public void Dates_in_bank_formats_are_read(string text, int y, int m, int d)
    {
        Assert.True(StatementReader.TryDate(text, out var date));
        Assert.Equal(new DateTime(y, m, d), date);
    }
}
