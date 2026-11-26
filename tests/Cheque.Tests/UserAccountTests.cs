using Cheque.Security;
using Xunit;

public class UserAccountTests
{
    private static string NewKeyFile() => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".keys");

    [Fact]
    public void A_new_setup_has_only_the_admin()
    {
        var path = NewKeyFile();
        var recovery = KeyVault.Create(path, "AdminPass#123");

        var user = Assert.Single(KeyVault.ListUsers(path));
        Assert.Equal("admin", user.Name);
        Assert.True(user.IsAdmin);
        Assert.NotNull(KeyVault.UnlockWithPassword(path, "admin", "AdminPass#123"));
        Assert.True(KeyVault.VerifyRecoveryKey(path, recovery));
    }

    [Fact]
    public void The_admin_adds_an_accountant_who_must_choose_a_password()
    {
        var path = NewKeyFile();
        KeyVault.Create(path, "AdminPass#123");
        var master = KeyVault.UnlockWithPassword(path, "admin", "AdminPass#123")!;

        var added = KeyVault.AddAccountant(path, " Nimal ", "Nimal Perera", "Temporary#1", master);
        Assert.Equal("nimal", added.Name);                       // stored in lower case
        Assert.True(KeyVault.MustChangePassword(path, "nimal"));
        Assert.Equal(master, KeyVault.UnlockWithPassword(path, "nimal", "Temporary#1"));

        // First sign-in: they choose their own; name and role stay
        KeyVault.SetPassword(path, "nimal", "MyOwnPass#99", master);
        var nimal = KeyVault.FindUser(path, "nimal")!;
        Assert.False(nimal.MustChange);
        Assert.Equal("Nimal Perera", nimal.DisplayName);
        Assert.Equal(KeyVault.AccountantRole, nimal.Role);
        Assert.Null(KeyVault.UnlockWithPassword(path, "nimal", "Temporary#1"));
        Assert.NotNull(KeyVault.UnlockWithPassword(path, "nimal", "MyOwnPass#99"));

        Assert.Equal(new[] { "admin", "nimal" }, KeyVault.ListUsers(path).Select(u => u.Name));
    }

    [Fact]
    public void Names_must_be_valid_and_unique()
    {
        var path = NewKeyFile();
        KeyVault.Create(path, "AdminPass#123");
        var master = KeyVault.UnlockWithPassword(path, "admin", "AdminPass#123")!;
        KeyVault.AddAccountant(path, "kamal", "Kamal", "Temporary#1", master);

        Assert.Throws<ArgumentException>(() => KeyVault.AddAccountant(path, "KAMAL", "Kamal 2", "Temporary#1", master));
        Assert.Throws<ArgumentException>(() => KeyVault.AddAccountant(path, "admin", "Fake admin", "Temporary#1", master));
        Assert.Throws<ArgumentException>(() => KeyVault.AddAccountant(path, "recovery", "R", "Temporary#1", master));
        Assert.Throws<ArgumentException>(() => KeyVault.AddAccountant(path, "ab", "Too short", "Temporary#1", master));
        Assert.Throws<ArgumentException>(() => KeyVault.AddAccountant(path, "bad/name", "Bad", "Temporary#1", master));
    }

    [Fact]
    public void A_forgotten_password_is_reset_and_a_leaver_is_removed_but_never_the_admin()
    {
        var path = NewKeyFile();
        KeyVault.Create(path, "AdminPass#123");
        var master = KeyVault.UnlockWithPassword(path, "admin", "AdminPass#123")!;
        KeyVault.AddAccountant(path, "sunil", "Sunil", "Temporary#1", master);
        KeyVault.SetPassword(path, "sunil", "Forgotten#1", master);

        KeyVault.ResetPassword(path, "sunil", "NewTemp#123", master);
        Assert.True(KeyVault.MustChangePassword(path, "sunil"));
        Assert.NotNull(KeyVault.UnlockWithPassword(path, "sunil", "NewTemp#123"));

        KeyVault.RemoveUser(path, "sunil");
        Assert.Null(KeyVault.FindUser(path, "sunil"));
        Assert.Null(KeyVault.UnlockWithPassword(path, "sunil", "NewTemp#123"));

        Assert.Throws<ArgumentException>(() => KeyVault.RemoveUser(path, "admin"));
        Assert.True(KeyVault.VerifyRecoveryKey(path, KeyVault.RegenerateRecoveryKey(path, master)));   // the other slots are intact
    }

    [Fact]
    public void An_older_setup_with_the_shared_accountant_still_works()
    {
        var path = NewKeyFile();
        KeyVault.Create(path, "AdminPass#123", "AcctPass#123");

        var acct = KeyVault.FindUser(path, "accountant")!;
        Assert.Equal("Accountant", acct.DisplayName);
        Assert.Equal(KeyVault.AccountantRole, acct.Role);
        Assert.NotNull(KeyVault.UnlockWithPassword(path, "accountant", "AcctPass#123"));
    }
}
