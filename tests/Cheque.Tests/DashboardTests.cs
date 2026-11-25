using Cheque.Core;
using Cheque.Data;
using Xunit;

public class DashboardServiceTests
{
    private static DashboardService Svc(TestEnv x) => new(x.Open, "admin");

    [Fact]
    public void Counts_follow_what_happened_today()
    {
        var x = TestEnv.Create();
        var a = x.NewDraft();
        var b = x.NewDraft();
        x.NewDraft();

        x.Cheques.MarkPrinted(a, "Epson", null);
        x.Cheques.Void(b, "WRONG_PAYEE", null);

        var d = Svc(x).Load(false);
        Assert.Equal(1, d.DraftsWaiting);
        Assert.Equal(1, d.PrintedToday);
        Assert.Equal(125050L, d.PrintedTodayCents);
        Assert.Equal(1, d.VoidedToday);
    }

    [Fact]
    public void A_book_that_is_nearly_finished_raises_an_alert()
    {
        var x = TestEnv.Create();
        Assert.Empty(Svc(x).Load(false).Alerts);               // 50 leaves left: all fine

        x.Banks.SetBookActive(x.Book, false);
        x.Banks.AddBook(x.Account, 201, 203);                  // only 3 leaves

        var alert = Assert.Single(Svc(x).Load(false).Alerts);
        Assert.Contains("only 3 leaves left", alert);
    }

    [Fact]
    public void Missing_setup_is_explained()
    {
        var x = TestEnv.Create();

        x.Banks.SetBookActive(x.Book, false);
        Assert.Contains("no cheque book", Assert.Single(Svc(x).Load(false).Alerts));

        x.Banks.SetAccountActive(x.Account, false);
        Assert.Contains("Add a bank account", Assert.Single(Svc(x).Load(false).Alerts));
    }

    [Fact]
    public void Admin_parts_are_only_loaded_for_the_admin()
    {
        var x = TestEnv.Create();
        using (var c = x.Open()) new AuditWriter(c).Write("accountant", "LOGIN_FAILED");

        var admin = Svc(x).Load(true);
        Assert.True(admin.LogChecked);
        Assert.True(admin.LogOk);
        Assert.Equal(1, admin.NeedAttentionToday);
        Assert.NotEmpty(admin.Recent);

        var accountant = Svc(x).Load(false);
        Assert.False(accountant.LogChecked);
        Assert.Empty(accountant.Recent);
    }
}