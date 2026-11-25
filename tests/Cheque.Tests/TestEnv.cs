using System.Data;
using Cheque.Core;
using Cheque.Data;

public class TestEnv
{
    public ChequeService Cheques = null!;
    public BankAccountService Banks = null!;
    public PayeeService Payees = null!;
    public TemplateService Templates = null!;
    public Func<IDbConnection> Open = null!;
    public long Account, Book, Payee;

    public static TestEnv Create()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var keyHex = new string('a', 64);
        var factory = new DbConnectionFactory(path);
        using (var c = factory.Open(keyHex)) Migrator.Run(c);
        Func<IDbConnection> open = () => factory.Open(keyHex);

        var x = new TestEnv
        {
            Open = open,
            Cheques = new ChequeService(open, "accountant"),
            Banks = new BankAccountService(open, "accountant", Convert.FromHexString(keyHex)),
            Payees = new PayeeService(open, "accountant"),
            Templates = new TemplateService(open, "accountant")
        };
        x.Payee = x.Payees.Add(new Payee { Name = "ABC Traders" });
        x.Account = x.Banks.AddAccount(new BankAccount { BankName = "Commercial Bank", AccountName = "ABC Pvt Ltd" }, "1234567890");
        x.Book = x.Banks.AddBook(x.Account, 101, 150);
        return x;
    }

    public long NewDraft(long cents = 125050) => Cheques.CreateDraft(Book, Payee, cents, DateTime.Today);
}