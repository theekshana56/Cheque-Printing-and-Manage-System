using Cheque.Data;
using Xunit;

public class SignInPresenceTests
{
    private static CompanyInfo NewCompany()
    {
        var folder = Path.Combine(Path.GetTempPath(), "presence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return new CompanyInfo(Guid.NewGuid().ToString("N"), "Test", Path.Combine(folder, "Test.chq"));
    }

    private static SignInPresence.Entry Entry(string user, string pc, string where)
        => new(SignInPresence.NewId(), user, user, pc, where, DateTime.UtcNow);

    [Fact]
    public void A_person_signed_in_elsewhere_is_seen()
    {
        var c = NewCompany();
        var e = Entry("admin", "OFFICE-PC2", SignInPresence.OverNetwork);
        SignInPresence.Write(c, e);

        var active = SignInPresence.Active(c, "admin");
        Assert.Single(active);
        Assert.Equal("OFFICE-PC2", active[0].Pc);
        Assert.Empty(SignInPresence.Active(c, "nimal"));
        Assert.Empty(SignInPresence.Active(c, "admin", exceptId: e.Id));
        Assert.NotNull(LocalSignIn.Problem(c, "admin"));
    }

    [Fact]
    public void A_sign_in_not_refreshed_for_3_minutes_no_longer_counts()
    {
        var c = NewCompany();
        var e = Entry("admin", "OFFICE-PC2", SignInPresence.OverNetwork);
        SignInPresence.Write(c, e);
        File.SetLastWriteTimeUtc(Path.Combine(SignInPresence.FolderOf(c), e.Id + ".json"), DateTime.UtcNow.AddMinutes(-4));

        Assert.Empty(SignInPresence.Active(c, "admin"));
        Assert.Null(LocalSignIn.Problem(c, "admin"));
    }

    [Fact]
    public void A_leftover_on_this_same_computer_does_not_block()
    {
        var c = NewCompany();
        SignInPresence.Write(c, Entry("admin", Environment.MachineName, SignInPresence.OnThisPc));
        Assert.Null(LocalSignIn.Problem(c, "admin"));
        Assert.Empty(SignInPresence.Active(c, "admin"));
    }

    [Fact]
    public void Signing_out_removes_the_sign_in()
    {
        var c = NewCompany();
        LocalSignIn.Begin(c, "admin", "Admin");
        Assert.Single(SignInPresence.Active(c, "admin"));
        LocalSignIn.End();
        Assert.Empty(SignInPresence.Active(c, "admin"));
    }
}
