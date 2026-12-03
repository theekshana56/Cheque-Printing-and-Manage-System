using System;
using System.Linq;
using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

// User roles (like QuickBooks): the Admin gives each user a role that says what they may do
public class RoleTests
{
    private static readonly DateTime Today = DateTime.Today;

    private static (TestEnv X, RoleService Roles) Setup()
    {
        var x = TestEnv.Create();
        return (x, new RoleService(x.Open, "admin"));
    }

    private static UserRole Role(RoleService roles, string name) => roles.List().Single(r => r.Name == name);

    [Fact]
    public void The_ready_made_roles_are_there_and_a_user_without_one_is_an_Accountant()
    {
        var (_, roles) = Setup();
        var list = roles.List();
        Assert.Equal("Accountant", list[0].Name);
        Assert.Contains(list, r => r.Name == "Cheque printer");
        Assert.Contains(list, r => r.Name == "Viewer");

        var access = roles.AccessFor("nimal");
        Assert.Equal("Accountant", access.RoleName);
        Assert.True(access.Allows(Permissions.ChequeWrite));
        Assert.False(access.Allows(Permissions.ReportsView));
    }

    [Fact]
    public void A_cheque_printer_cannot_write_cheques_until_given_the_Accountant_role_again()
    {
        var (x, roles) = Setup();
        roles.Assign("nimal", "Nimal", Role(roles, "Cheque printer").Id);
        var nimal = new ChequeService(x.Open, "nimal");

        Assert.Throws<InvalidOperationException>(() => nimal.CreateDraft(x.Book, x.Payee, 1000, Today));
        Assert.Equal("Cheque printer", roles.AccessFor("nimal").RoleName);

        roles.Assign("nimal", "Nimal", Role(roles, "Accountant").Id);
        Assert.Equal(Role(roles, "Accountant").Id, roles.Members()["nimal"]);
        nimal.CreateDraft(x.Book, x.Payee, 1000, Today);
    }

    [Fact]
    public void A_role_can_limit_the_amount_of_a_cheque()
    {
        var (x, roles) = Setup();
        var id = roles.Save(new UserRole
        {
            Name = "Petty cash",
            Permissions = { Permissions.ChequeWrite, Permissions.ChequePrint },
            MaxAmountCents = 100_000                                       // 1,000.00
        });
        roles.Assign("kamal", "Kamal", id);
        var kamal = new ChequeService(x.Open, "kamal");

        kamal.CreateDraft(x.Book, x.Payee, 50_000, Today);
        var ex = Assert.Throws<InvalidOperationException>(() => kamal.CreateDraft(x.Book, x.Payee, 150_000, Today));
        Assert.Contains("1,000.00", ex.Message);
    }

    [Fact]
    public void A_cheque_writer_cannot_void()
    {
        var (x, roles) = Setup();
        var draft = x.NewDraft();
        roles.Assign("nimal", "Nimal", Role(roles, "Cheque writer").Id);
        Assert.Throws<InvalidOperationException>(() => new ChequeService(x.Open, "nimal").Void(draft, "WRONG_AMOUNT", null));
    }

    [Fact]
    public void An_approver_can_approve_large_cheques_but_not_one_they_wrote()
    {
        var (x, roles) = Setup();
        using (var c = x.Open())
            c.Execute("INSERT OR REPLACE INTO app_setting (setting_key, setting_value) VALUES ('approval_limit_cents', '100000')");

        var large = x.NewDraft(500_000);                                  // written by the accountant
        Assert.True(x.Cheques.Get(large)!.NeedsApproval);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.Approve(large));   // an accountant cannot approve

        var id = roles.Save(new UserRole
        {
            Name = "Writer and approver",
            Permissions = { Permissions.ChequeWrite, Permissions.ChequeApprove }
        });
        roles.Assign("sunil", "Sunil", id);
        var sunil = new ChequeService(x.Open, "sunil");
        sunil.Approve(large);
        Assert.False(x.Cheques.Get(large)!.NeedsApproval);

        var own = sunil.CreateDraft(x.Book, x.Payee, 500_000, Today);
        Assert.Throws<InvalidOperationException>(() => sunil.Approve(own));
    }

    [Fact]
    public void Ready_made_roles_and_roles_in_use_cannot_be_deleted()
    {
        var (_, roles) = Setup();
        Assert.Throws<InvalidOperationException>(() => roles.Delete(Role(roles, "Viewer").Id));

        var id = roles.Save(new UserRole { Name = "Temporary" });
        roles.Assign("nimal", "Nimal", id);
        Assert.Throws<InvalidOperationException>(() => roles.Delete(id));

        roles.Assign("nimal", "Nimal", Role(roles, "Accountant").Id);
        roles.Delete(id);
        Assert.DoesNotContain(roles.List(), r => r.Name == "Temporary");
    }

    [Fact]
    public void The_Accountant_role_can_be_changed_and_holds_users_without_a_role_to_it()
    {
        var (x, roles) = Setup();
        var draft = x.NewDraft();                                         // written by "accountant", who has no role saved
        var accountant = Role(roles, "Accountant");
        accountant.Permissions.Remove(Permissions.ChequeVoid);
        roles.Save(accountant);

        Assert.False(roles.AccessFor("accountant").Allows(Permissions.ChequeVoid));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.Void(draft, "WRONG_AMOUNT", null));
        new ChequeService(x.Open, "admin").Void(draft, "WRONG_AMOUNT", null);   // the Admin is never limited
        Assert.Throws<InvalidOperationException>(() => roles.Delete(accountant.Id));
    }

    [Fact]
    public void Everyone_gets_a_saved_role_and_names_must_be_unique()
    {
        var (_, roles) = Setup();
        roles.EnsureMembers(new[] { "admin", "nimal", "kamal" });
        var members = roles.Members();
        Assert.Equal(2, members.Count);                                   // never the Admin
        Assert.Equal(2, Role(roles, "Accountant").UserCount);

        Assert.Throws<InvalidOperationException>(() => roles.Save(new UserRole { Name = "viewer" }));   // same name, any case
        Assert.Throws<InvalidOperationException>(() => roles.Save(new UserRole { Name = "  " }));
    }

    [Fact]
    public void Role_changes_are_written_to_the_activity_log()
    {
        var (x, roles) = Setup();
        var id = roles.Save(new UserRole { Name = "Auditor", Permissions = { Permissions.ReportsView } });
        roles.Assign("nimal", "Nimal", id);

        using var c = x.Open();
        var actions = c.Query<string>("SELECT action FROM audit_log").ToList();
        Assert.Contains("ROLE_ADDED", actions);
        Assert.Contains("USER_ROLE_CHANGED", actions);
        Assert.True(new AuditWriter(c).Verify().Ok);
    }
}
