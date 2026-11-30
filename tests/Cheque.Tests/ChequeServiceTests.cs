using System.Data;
using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class ChequeServiceTests
{
    private static readonly DateTime Today = DateTime.Today;

    private class Ctx
    {
        public ChequeService Cheques = null!;
        public BankAccountService Banks = null!;
        public PayeeService Payees = null!;
        public Func<IDbConnection> Open = null!;
        public long Account, Book, Payee;
    }

    private static Ctx Setup(int first = 101, int last = 110)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var keyHex = new string('a', 64);
        var factory = new DbConnectionFactory(path);
        using (var c = factory.Open(keyHex)) Migrator.Run(c);
        Func<IDbConnection> open = () => factory.Open(keyHex);

        var x = new Ctx
        {
            Open = open,
            Cheques = new ChequeService(open, "accountant"),
            Banks = new BankAccountService(open, "accountant", Convert.FromHexString(keyHex)),
            Payees = new PayeeService(open, "accountant")
        };
        x.Payee = x.Payees.Add(new Payee { Name = "ABC Traders" });
        x.Account = x.Banks.AddAccount(new BankAccount { BankName = "Commercial Bank", AccountName = "ABC Pvt Ltd" }, "1234567890");
        x.Book = x.Banks.AddBook(x.Account, first, last);
        return x;
    }

    private static void MarkPrinted(Ctx x, long chequeId)
    {
        using var c = x.Open();
        c.Execute("UPDATE cheque SET status = 'PRINTED' WHERE id = @chequeId", new { chequeId });
    }

    [Fact]
    public void Cheque_numbers_are_assigned_in_order_and_the_book_runs_out()
    {
        var x = Setup(101, 103);
        x.Cheques.CreateDraft(x.Book, x.Payee, 125050, Today);
        x.Cheques.CreateDraft(x.Book, x.Payee, 200000, Today);

        Assert.Equal(new[] { 102, 101 }, x.Cheques.List(null, null).Select(r => r.Number).ToArray());

        x.Cheques.CreateDraft(x.Book, x.Payee, 300000, Today);                 // number 103, the last leaf
        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today));
    }

    [Fact]
    public void Amount_date_payee_and_book_are_checked()
    {
        var x = Setup();
        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 0, Today));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 100_000_000_001, Today));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today.AddDays(-200)));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today.AddYears(2)));

        x.Payees.SetActive(x.Payee, false);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today));
        x.Payees.SetActive(x.Payee, true);

        x.Banks.SetBookActive(x.Book, false);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today));
    }

    [Fact]
    public void A_draft_can_be_edited_but_a_printed_cheque_cannot()
    {
        var x = Setup();
        var id = x.Cheques.CreateDraft(x.Book, x.Payee, 125050, Today);

        x.Cheques.UpdateDraft(id, x.Payee, 150000, Today);
        Assert.Equal(150000, x.Cheques.Get(id)!.AmountCents);

        using (var c = x.Open())
        {
            var details = c.ExecuteScalar<string>("SELECT details FROM audit_log ORDER BY id DESC LIMIT 1");
            Assert.Contains("1,250.50", details);
            Assert.Contains("1,500.00", details);
        }

        MarkPrinted(x, id);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.UpdateDraft(id, x.Payee, 999900, Today));
    }

    [Fact]
    public void Voiding_needs_a_reason_and_the_number_stays_used()
    {
        var x = Setup(101, 110);
        var draft = x.Cheques.CreateDraft(x.Book, x.Payee, 125050, Today);
        var printed = x.Cheques.CreateDraft(x.Book, x.Payee, 200000, Today);
        var third = x.Cheques.CreateDraft(x.Book, x.Payee, 300000, Today);
        MarkPrinted(x, printed);

        x.Cheques.Void(draft, "WRONG_PAYEE", null);
        x.Cheques.Void(printed, "MISPRINT", "paper jam");

        Assert.Equal("VOID", x.Cheques.Get(draft)!.Status);
        Assert.Equal("Misprint or printer problem", x.Cheques.Get(printed)!.ReasonText);

        Assert.Throws<InvalidOperationException>(() => x.Cheques.Void(draft, "WRONG_PAYEE", null));   // already void
        Assert.Throws<InvalidOperationException>(() => x.Cheques.Void(third, "NOT_A_REASON", null));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.Void(third, "OTHER", ""));           // note required

        // number 101 and 102 are still used: the next cheque is 104
        var next = x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today);
        Assert.Equal(104, x.Cheques.Get(next)!.Number);

        using var conn = x.Open();
        var actions = conn.Query<string>(
            "SELECT action FROM audit_log WHERE action LIKE 'CHEQUE_%' AND action NOT LIKE 'CHEQUE_BOOK%' ORDER BY id").ToList();
        Assert.Equal(new[]
        {
            "CHEQUE_CREATED", "CHEQUE_CREATED", "CHEQUE_CREATED",
            "CHEQUE_DRAFT_VOIDED", "CHEQUE_VOIDED", "CHEQUE_CREATED"
        }, actions);
    }

    [Fact]
    public void A_spoiled_leaf_uses_up_its_number()
    {
        var x = Setup(101, 110);
        x.Cheques.SpoilNextLeaf(x.Book, "LOST", null);

        var spoiled = x.Cheques.List(null, null).Single();
        Assert.Equal(101, spoiled.Number);
        Assert.Equal("VOID", spoiled.Status);
        Assert.Null(spoiled.AmountCents);

        var id = x.Cheques.CreateDraft(x.Book, x.Payee, 125050, Today);
        Assert.Equal(102, x.Cheques.Get(id)!.Number);
    }

    [Fact]
    public void Every_cheque_action_is_logged_with_full_details_and_the_chain_stays_valid()
    {
        var x = Setup();
        x.Cheques.CreateDraft(x.Book, x.Payee, 125050, Today);

        using var conn = x.Open();
        var details = conn.ExecuteScalar<string>("SELECT details FROM audit_log ORDER BY id DESC LIMIT 1");
        Assert.Contains("000101", details);
        Assert.Contains("ABC Traders", details);
        Assert.Contains("LKR 1,250.50", details);
        Assert.Contains("Commercial Bank ****7890", details);

        Assert.True(new AuditWriter(conn).Verify().Ok);
    }

    [Fact]
    public void Only_books_with_leaves_left_are_offered()
    {
        var x = Setup(101, 102);
        Assert.Single(x.Cheques.OpenBooks());

        x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today);
        x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today);
        Assert.Empty(x.Cheques.OpenBooks());                       // book is finished

        x.Banks.AddBook(x.Account, 103, 120);
        var open = Assert.Single(x.Cheques.OpenBooks());
        Assert.Equal(103, open.NextNumber);
        Assert.Equal(18, open.Left);
    }

    [Fact]
    public void The_Admin_can_delete_an_unsent_draft_and_its_number_is_used_again()
    {
        var x = TestEnv.Create();
        var first = x.NewDraft();
        var second = x.NewDraft();
        var firstNumber = x.Cheques.Get(first)!.Number;
        var secondNumber = x.Cheques.Get(second)!.Number;

        x.Cheques.LogTestPrint(second, "Test printer", null);      // a test print on plain paper does not stop it
        x.Cheques.DeleteDraft(second);
        Assert.Null(x.Cheques.Get(second));
        Assert.Equal(secondNumber, x.Cheques.Get(x.NewDraft())!.Number);

        // A number freed in the middle of the book is used first
        x.Cheques.DeleteDraft(first);
        Assert.Equal(firstNumber, x.Cheques.Get(x.NewDraft())!.Number);
    }

    [Fact]
    public void A_draft_sent_to_the_printer_cannot_be_deleted()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        x.Cheques.LogPrintSent(id, "Printer", null);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.DeleteDraft(id));
        Assert.NotNull(x.Cheques.Get(id));
    }
}
