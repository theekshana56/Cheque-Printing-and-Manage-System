using Cheque.Security;
using Xunit;

public class KeyVaultTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".keys");

    [Fact]
    public void Right_password_unlocks_and_wrong_fails()
    {
        var path = TempFile();
        KeyVault.Create(path, "AdminPass#1", "AcctPass#1");

        Assert.NotNull(KeyVault.UnlockWithPassword(path, "admin", "AdminPass#1"));
        Assert.Null(KeyVault.UnlockWithPassword(path, "admin", "wrong"));
        Assert.Null(KeyVault.UnlockWithPassword(path, "admin", "AcctPass#1"));
    }

    [Fact]
    public void Both_users_get_the_same_master_key()
    {
        var path = TempFile();
        KeyVault.Create(path, "AdminPass#1", "AcctPass#1");

        var a = KeyVault.UnlockWithPassword(path, "admin", "AdminPass#1");
        var b = KeyVault.UnlockWithPassword(path, "accountant", "AcctPass#1");
        Assert.Equal(a, b);
    }

    [Fact]
    public void Recovery_key_unlocks()
    {
        var path = TempFile();
        var recovery = KeyVault.Create(path, "AdminPass#1", "AcctPass#1");

        var viaPassword = KeyVault.UnlockWithPassword(path, "admin", "AdminPass#1");
        var viaRecovery = KeyVault.UnlockWithRecovery(path, recovery);
        Assert.Equal(viaPassword, viaRecovery);
        Assert.Null(KeyVault.UnlockWithRecovery(path, "0000"));
    }

    [Fact]
    public void Vendor_reset_gives_new_admin_access()
    {
        using var vendor = System.Security.Cryptography.RSA.Create(2048);
        var path = TempFile();
        KeyVault.Create(path, "AdminPass#1", "AcctPass#1", vendor.ExportSubjectPublicKeyInfo());
        var original = KeyVault.UnlockWithPassword(path, "admin", "AdminPass#1");

        Assert.True(KeyVault.VendorResetAdmin(path, vendor, "TempPass#9"));

        var after = KeyVault.UnlockWithPassword(path + ".recovered", "admin", "TempPass#9");
        Assert.Equal(original, after);
        Assert.Null(KeyVault.UnlockWithPassword(path + ".recovered", "admin", "AdminPass#1"));
    }
}