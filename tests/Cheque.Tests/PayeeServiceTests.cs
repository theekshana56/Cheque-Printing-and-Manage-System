using System.Data;
using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class PayeeServiceTests
{
    private static (PayeeService Svc, Func<IDbConnection> Open) NewService()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var key = new string('a', 64);
        var factory = new DbConnectionFactory(path);
        using (var c = factory.Open(key)) Migrator.Run(c);

        Func<IDbConnection> open = () => factory.Open(key);
        return (new PayeeService(open, "accountant"), open);
    }

    [Fact]
    public void Added_payee_can_be_found_by_search()
    {
        var (svc, _) = NewService();
        svc.Add(new Payee { Name = "ABC Traders", Contact = "077 123 4567" });

        var found = svc.Search("abc", false);
        Assert.Single(found);
        Assert.Equal("ABC Traders", found[0].Name);
    }

    [Fact]
    public void Duplicate_name_is_rejected_ignoring_case()
    {
        var (svc, _) = NewService();
        svc.Add(new Payee { Name = "ABC Traders" });

        Assert.Throws<InvalidOperationException>(() => svc.Add(new Payee { Name = "abc traders" }));
    }

    [Fact]
    public void Deactivated_payee_is_hidden_unless_requested()
    {
        var (svc, _) = NewService();
        var id = svc.Add(new Payee { Name = "Old Supplier" });

        svc.SetActive(id, false);

        Assert.Empty(svc.Search("", false));
        Assert.Single(svc.Search("", true));
    }

    [Fact]
    public void Every_change_is_logged_and_the_log_chain_stays_valid()
    {
        var (svc, open) = NewService();
        var id = svc.Add(new Payee { Name = "ABC Traders" });
        svc.Update(new Payee { Id = id, Name = "ABC Trading Co" });
        svc.SetActive(id, false);

        using var conn = open();
        var actions = conn.Query<string>("SELECT action FROM audit_log ORDER BY id").ToList();
        Assert.Equal(new[] { "PAYEE_ADDED", "PAYEE_EDITED", "PAYEE_DEACTIVATED" }, actions);
        Assert.True(new AuditWriter(conn).Verify().Ok);
    }
}