using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

// Deleting a payee, like QuickBooks: only when no cheque carries the name, and only by the Admin
public class PayeeDeleteTests
{
    private static PayeeService AdminPayees(TestEnv x) => new(x.Open, "admin");

    [Fact]
    public void An_unused_payee_is_deleted_and_logged()
    {
        var x = TestEnv.Create();
        var id = x.Payees.Add(new Payee { Name = "Typo Traders" });

        Assert.True(AdminPayees(x).Usage(id).CanDelete);
        AdminPayees(x).Delete(id);

        Assert.DoesNotContain(x.Payees.Search("", true), p => p.Id == id);
        using var conn = x.Open();
        Assert.Equal(1, conn.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM audit_log WHERE action = 'PAYEE_DELETED' AND details = 'Typo Traders'"));
    }

    [Fact]
    public void Only_the_admin_can_delete()
    {
        var x = TestEnv.Create();
        var id = x.Payees.Add(new Payee { Name = "Typo Traders" });

        var ex = Assert.Throws<InvalidOperationException>(() => x.Payees.Delete(id));     // "accountant"
        Assert.Contains("Admin", ex.Message);
        Assert.Single(x.Payees.Search("Typo", true));
    }

    [Fact]
    public void A_payee_with_a_draft_is_kept_until_the_draft_is_deleted()
    {
        var x = TestEnv.Create();
        var draft = x.NewDraft();

        var u = AdminPayees(x).Usage(x.Payee);
        Assert.Equal(1, u.Drafts);
        Assert.False(u.CanDelete);
        var ex = Assert.Throws<InvalidOperationException>(() => AdminPayees(x).Delete(x.Payee));
        Assert.Contains("draft", ex.Message);

        x.Cheques.DeleteDraft(draft);
        AdminPayees(x).Delete(x.Payee);
        Assert.Empty(x.Payees.Search("ABC", true));
    }

    [Fact]
    public void A_payee_on_a_printed_or_void_cheque_can_never_be_deleted()
    {
        var x = TestEnv.Create();
        var printed = x.NewDraft(50_000);
        x.Cheques.MarkPrinted(printed, "Epson", null);
        var voided = x.NewDraft(60_000);
        x.Cheques.Void(voided, "WRONG_PAYEE", null);

        var u = AdminPayees(x).Usage(x.Payee);
        Assert.Equal(2, u.Records);
        var ex = Assert.Throws<InvalidOperationException>(() => AdminPayees(x).Delete(x.Payee));
        Assert.Contains("Deactivate", ex.Message);
        Assert.Single(x.Payees.Search("ABC", true));

        x.Payees.SetActive(x.Payee, false);       // what they can do instead
        Assert.Empty(x.Payees.Search("ABC", false));
    }

    [Fact]
    public void Planned_payments_go_with_the_payee()
    {
        var x = TestEnv.Create();
        var cal = new CalendarService(x.Open, "accountant");
        cal.AddPlanned(new PlannedPayment
        {
            PayeeId = x.Payee, AmountCents = 100_000, FirstDate = CalendarRules.Day(DateTime.Today.AddDays(5)),
            Repeat = Repeats.Monthly, RemindDays = 3
        });

        Assert.Equal(1, AdminPayees(x).Usage(x.Payee).Plans);
        AdminPayees(x).Delete(x.Payee);

        Assert.Empty(cal.ListPlanned(true));
    }
}
