using Cheque.Core;
using Cheque.Data;
using Xunit;

public class ReportRulesTests
{
    private static ChequeFact F(long id, long number, long book = 1, long payee = 1,
                                long cents = 100_000, string status = "PRINTED",
                                DateTime? printed = null, DateTime? voided = null)
        => new()
        {
            Id = id,
            Number = number,
            BookId = book,
            PayeeId = payee,
            PayeeName = "Ceylon Traders",
            AmountCents = cents,
            Status = status,
            PrintedAt = printed,
            VoidedAt = voided,
            VoidReason = status == "VOID" ? "MISPRINT" : null
        };

    private static readonly DateTime Tue10 = new(2026, 11, 17, 10, 0, 0);

    [Fact]
    public void Voided_after_printing_is_flagged()
    {
        var flags = ReportRules.Find(new[] { F(1, 101, status: "VOID", printed: Tue10, voided: Tue10) });
        Assert.Contains(flags, f => f.Code == ReportRules.VoidAfterPrint && f.ChequeId == 1);
    }

    [Fact]
    public void Voided_before_printing_is_not_flagged()
    {
        var flags = ReportRules.Find(new[] { F(1, 101, status: "VOID", voided: Tue10) });
        Assert.DoesNotContain(flags, f => f.Code == ReportRules.VoidAfterPrint);
    }

    [Fact]
    public void Same_payee_and_amount_is_flagged_once_and_voids_are_ignored()
    {
        var flags = ReportRules.Find(new[]
        {
            F(1, 101, printed: Tue10), F(2, 102, printed: Tue10),
            F(3, 103, printed: Tue10, status: "VOID", voided: Tue10)
        });
        var dup = Assert.Single(flags, f => f.Code == ReportRules.Duplicate);
        Assert.Contains("000101", dup.Detail);
        Assert.Contains("000102", dup.Detail);
        Assert.DoesNotContain("000103", dup.Detail);
    }

    [Fact]
    public void Large_amounts_are_flagged()
    {
        var flags = ReportRules.Find(new[] { F(1, 101, cents: 100_000_000, printed: Tue10), F(2, 102, payee: 2, cents: 99_999_999, printed: Tue10) });
        var large = Assert.Single(flags, f => f.Code == ReportRules.Large);
        Assert.Equal(1, large.ChequeId);
    }

    [Fact]
    public void Three_voids_in_one_day_are_flagged_but_two_are_not()
    {
        var two = new[] { F(1, 101, status: "VOID", voided: Tue10), F(2, 102, status: "VOID", voided: Tue10) };
        Assert.DoesNotContain(ReportRules.Find(two), f => f.Code == ReportRules.ManyVoids);

        var three = two.Append(F(3, 103, status: "VOID", voided: Tue10)).ToList();
        Assert.Single(ReportRules.Find(three), f => f.Code == ReportRules.ManyVoids);
    }

    [Fact]
    public void Missing_numbers_in_a_book_are_reported_as_ranges()
    {
        var flags = ReportRules.Find(new[]
        {
            F(1, 101), F(2, 102, payee: 2), F(3, 105, payee: 3), F(4, 107, payee: 4),
            F(5, 201, book: 2, payee: 5), F(6, 202, book: 2, payee: 6)     // other book: no gap
        });
        var gaps = flags.Where(f => f.Code == ReportRules.Gap).Select(f => f.Detail).ToList();
        Assert.Equal(2, gaps.Count);
        Assert.Contains(gaps, d => d.Contains("000103") && d.Contains("000104"));
        Assert.Contains(gaps, d => d.Contains("000106") && !d.Contains("to"));
    }

    [Fact]
    public void Printing_outside_working_hours_or_on_weekends_is_flagged()
    {
        var facts = new[]
        {
            F(1, 101, payee: 1, printed: new DateTime(2026, 11, 17, 10, 0, 0)),   // Tuesday morning: fine
            F(2, 102, payee: 2, printed: new DateTime(2026, 11, 17, 22, 15, 0)),  // Tuesday night
            F(3, 103, payee: 3, printed: new DateTime(2026, 11, 21, 10, 0, 0))    // Saturday
        };
        var late = ReportRules.Find(facts).Where(f => f.Code == ReportRules.AfterHours).Select(f => f.ChequeId).ToList();
        Assert.Equal(new long?[] { 2, 3 }, late);
    }

    [Fact]
    public void Daily_report_totals_only_that_day()
    {
        var monday = new DateTime(2026, 11, 16, 11, 0, 0);
        var facts = new[]
        {
            F(1, 101, payee: 1, cents: 50_000, printed: Tue10),
            F(2, 102, payee: 2, cents: 70_000, printed: Tue10),
            F(3, 103, payee: 3, cents: 90_000, printed: monday),
            F(4, 104, payee: 4, status: "VOID", voided: Tue10)
        };
        var report = DailyReport.Build(facts, Tue10, ReportRules.Find(facts));
        Assert.Equal(2, report.Printed.Count);
        Assert.Equal(120_000, report.PrintedCents);
        Assert.Single(report.Voided);
    }
}

public class ReportServiceTests
{
    [Fact]
    public void Facts_include_print_time_and_a_void_after_print_is_flagged()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        x.Cheques.MarkPrinted(id, "Epson", null);
        x.Cheques.Void(id, "MISPRINT", null);

        var svc = new ReportService(x.Open);
        var fact = Assert.Single(svc.LoadFacts());
        Assert.Equal("VOID", fact.Status);
        Assert.NotNull(fact.PrintedAt);
        Assert.NotNull(fact.VoidedAt);
        Assert.Contains(svc.Flags(), f => f.Code == ReportRules.VoidAfterPrint);
    }

    [Fact]
    public void Daily_report_for_today_counts_todays_work()
    {
        var x = TestEnv.Create();
        var a = x.NewDraft();
        x.NewDraft();
        x.Cheques.MarkPrinted(a, "Epson", null);

        var report = new ReportService(x.Open).Daily(DateTime.Today);
        Assert.Single(report.Printed);
        Assert.Equal(2, report.DraftsCreated);
    }
}