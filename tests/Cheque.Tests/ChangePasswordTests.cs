using Cheque.Security;
using Xunit;

public class ChangePasswordTests
{
    private static string NewKeyFile(out string recovery)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".key");
        recovery = KeyVault.Create(path, "admin-password-1", "accountant-password-1");
        return path;
    }

    [Fact]
    public void The_right_current_password_changes_it()
    {
        var f = NewKeyFile(out _);
        Assert.True(KeyVault.ChangePassword(f, "accountant", "accountant-password-1", "brand-new-password"));

        Assert.Null(KeyVault.UnlockWithPassword(f, "accountant", "accountant-password-1"));
        Assert.NotNull(KeyVault.UnlockWithPassword(f, "accountant", "brand-new-password"));
    }

    [Fact]
    public void A_wrong_current_password_changes_nothing()
    {
        var f = NewKeyFile(out _);
        Assert.False(KeyVault.ChangePassword(f, "accountant", "not-the-password", "brand-new-password"));

        Assert.NotNull(KeyVault.UnlockWithPassword(f, "accountant", "accountant-password-1"));
        Assert.Null(KeyVault.UnlockWithPassword(f, "accountant", "brand-new-password"));
    }

    [Fact]
    public void The_other_user_and_the_recovery_key_are_untouched()
    {
        var f = NewKeyFile(out var recovery);
        KeyVault.ChangePassword(f, "admin", "admin-password-1", "another-new-password");

        Assert.NotNull(KeyVault.UnlockWithPassword(f, "accountant", "accountant-password-1"));
        Assert.True(KeyVault.VerifyRecoveryKey(f, recovery));
    }

    [Fact]
    public void The_database_key_stays_the_same()
    {
        var f = NewKeyFile(out _);
        var before = KeyVault.UnlockWithPassword(f, "admin", "admin-password-1")!;
        KeyVault.ChangePassword(f, "admin", "admin-password-1", "another-new-password");
        var after = KeyVault.UnlockWithPassword(f, "admin", "another-new-password")!;
        Assert.Equal(before, after);
    }
}