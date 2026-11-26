using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class CalendarTests
{
    private static DateTime D(string s) => CalendarRules.ParseDay(s)!.Value;

    private static PlannedPayment Plan(string first, string repeat, string? end = null)
        => new() { PayeeId = 1, AmountCents = 2_500_000, FirstDate = first, Repeat = repeat, EndDate = end };

    [Fact]
    public void A_monthly_payment_on_the_31st_falls_on_the_last_day_of_short_months()
    {
        var dates = CalendarRules.Occurrences(Plan("2026-01-31", Repeats.Monthly), D("2026-01-01"), D("2026-04-30")).ToList();
        Assert.Equal(new[] { D("2026-01-31"), D("2026-02-28"), D("2026-03-31"), D("2026-04-30") }, dates);
    }

    [Fact]
    public void Weekly_once_end_dates_and_old_plans_give_the_right_days()
    {
        var weekly = CalendarRules.Occurrences(Plan("2026-12-01", Repeats.Weekly, "2026-12-20"), D("2026-11-01"), D("2027-01-31"));
        Assert.Equal(new[] { D("2026-12-01"), D("2026-12-08"), D("2026-12-15") }, weekly);

        Assert.Empty(CalendarRules.Occurrences(Plan("2026-12-05", Repeats.Once), D("2027-01-01"), D("2027-01-31")));
        Assert.Single(CalendarRules.Occurrences(Plan("2026-12-05", Repeats.Once), D("2026-12-01"), D("2026-12-31")));

        // A plan that started years ago still lands on the right day
        Assert.Equal(new[] { D("2026-12-15") },
                     CalendarRules.Occurrences(Plan("2020-01-15", Repeats.Monthly), D("2026-12-01"), D("2026-12-31")));
        Assert.Equal(new[] { D("2026-03-10") },
                     CalendarRules.Occurrences(Plan("2019-03-10", Repeats.Yearly), D("2026-01-01"), D("2026-12-31")));
    }

    [Fact]
    public void A_planned_payment_stays_until_a_cheque_is_written_or_it_is_skipped()
    {
        var x = TestEnv.Create();
        var cal = new CalendarService(x.Open, "accountant");
        var due = DateTime.Today.AddDays(2);

        var id = cal.AddPlanned(new PlannedPayment
        {
            PayeeId = x.Payee, AmountCents = 2_500_000, FirstDate = CalendarRules.Day(due),
            Repeat = Repeats.Monthly, RemindDays = 3, BankAccountId = x.Account, Note = "Office rent"
        });

        var soon = Assert.Single(cal.DueSoon(DateTime.Today));
        Assert.Equal(CalendarItem.Planned, soon.Kind);
        Assert.Equal(id, soon.PlannedId);
        Assert.Equal(2, cal.Items(DateTime.Today, due.AddMonths(1)).Count(i => i.PlannedId == id));

        // A cheque is written for it: it leaves the reminders, and the cheque shows on its date instead
        var cheque = x.Cheques.CreateDraft(x.Book, x.Payee, 2_500_000, due);
        cal.MarkWritten(id, due, cheque);
        var nowDue = cal.DueSoon(DateTime.Today);
        Assert.DoesNotContain(nowDue, i => i.PlannedId == id);
        Assert.Contains(nowDue, i => i.ChequeId == cheque && i.Kind == CalendarItem.Draft);

        // The next month is skipped
        cal.Skip(id, due.AddMonths(1), "Paid by bank transfer");
        Assert.DoesNotContain(cal.Items(DateTime.Today, due.AddMonths(1)), i => i.PlannedId == id);
        Assert.Contains(cal.Items(DateTime.Today, due.AddMonths(2)), i => i.PlannedId == id);   // later months stay

        Assert.Equal(CalendarRules.Day(due.AddMonths(2)), cal.ListPlanned(false).Single().NextText);   // the next one to pay
        using (var c = x.Open())
        {
            Assert.Equal("PLANNED_PAYMENT_SKIPPED", c.ExecuteScalar<string>("SELECT action FROM audit_log ORDER BY id DESC LIMIT 1"));
            Assert.True(new AuditWriter(c).Verify().Ok);
        }

        // Stopped plans give no reminders
        cal.SetPlannedActive(id, false);
        Assert.DoesNotContain(cal.Items(DateTime.Today, due.AddMonths(3)), i => i.PlannedId == id);
    }

    [Fact]
    public void Overdue_payments_and_printed_cheques_due_soon_are_in_the_reminder()
    {
        var x = TestEnv.Create();
        var cal = new CalendarService(x.Open, "accountant");
        cal.AddPlanned(new PlannedPayment
        {
            PayeeId = x.Payee, AmountCents = 100_000, FirstDate = CalendarRules.Day(DateTime.Today.AddDays(-5)),
            Repeat = Repeats.Once, RemindDays = 1
        });
        var printed = x.Cheques.CreateDraft(x.Book, x.Payee, 50_000, DateTime.Today.AddDays(1));
        x.Cheques.MarkPrinted(printed, "Epson", null);
        var later = x.Cheques.CreateDraft(x.Book, x.Payee, 70_000, DateTime.Today.AddDays(20));
        x.Cheques.MarkPrinted(later, "Epson", null);

        var due = cal.DueSoon(DateTime.Today);
        Assert.Contains(due, i => i.Kind == CalendarItem.Overdue);
        Assert.Contains(due, i => i.ChequeId == printed && i.Kind == CalendarItem.Printed);
        Assert.DoesNotContain(due, i => i.ChequeId == later);       // too far ahead to remind about yet

        var text = CalendarRules.ReminderText(due)!;
        Assert.Contains("1 overdue", text);
        Assert.Contains("1,500.00", text);
    }

    [Fact]
    public void A_wrong_plan_is_refused()
    {
        var x = TestEnv.Create();
        var cal = new CalendarService(x.Open, "accountant");
        var ok = new PlannedPayment { PayeeId = x.Payee, AmountCents = 1000, FirstDate = "2026-12-01", Repeat = Repeats.Monthly };

        Assert.Throws<InvalidOperationException>(() => cal.AddPlanned(new PlannedPayment
            { PayeeId = x.Payee, AmountCents = 0, FirstDate = "2026-12-01", Repeat = Repeats.Monthly }));
        Assert.Throws<InvalidOperationException>(() => cal.AddPlanned(new PlannedPayment
            { PayeeId = x.Payee, AmountCents = 1000, FirstDate = "2026-12-01", Repeat = Repeats.Monthly, EndDate = "2026-11-01" }));
        Assert.Throws<InvalidOperationException>(() => cal.AddPlanned(new PlannedPayment
            { PayeeId = 999, AmountCents = 1000, FirstDate = "2026-12-01", Repeat = Repeats.Monthly }));

        Assert.True(cal.AddPlanned(ok) > 0);
    }

    [Fact]
    public void Each_payment_says_how_many_days_are_left()
    {
        CalendarItem At(int days, string kind = CalendarItem.Planned) => new() { Date = DateTime.Today.AddDays(days), Kind = kind };

        Assert.Equal("10 days left", At(10).DaysText);
        Assert.Equal("1 day left", At(1).DaysText);
        Assert.Equal("Due today", At(0).DaysText);
        Assert.Equal("1 day overdue", At(-1, CalendarItem.Overdue).DaysText);
        Assert.Equal("4 days overdue", At(-4, CalendarItem.Overdue).DaysText);
        Assert.True(At(-4, CalendarItem.Overdue).IsLate);

        // A printed cheque has nothing left to do, even when its date has passed
        var printed = At(-3, CalendarItem.Printed);
        Assert.False(printed.NeedsAction);
        Assert.False(printed.IsLate);
        Assert.Equal("Printed", printed.DaysText);

        var spoiled = At(-2, CalendarItem.Void);
        Assert.False(spoiled.NeedsAction);
        Assert.True(spoiled.IsVoid);
        Assert.Equal("Void", spoiled.DaysText);
        Assert.Equal("—", spoiled.AmountText);
    }
}
