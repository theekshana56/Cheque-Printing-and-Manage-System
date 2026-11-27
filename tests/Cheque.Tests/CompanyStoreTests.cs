using Cheque.Data;
using Cheque.Security;
using Dapper;

// Companies: each one its own folder with its own data, users and backups (like QuickBooks company files)
public class CompanyStoreTests
{
    private static string NewDataDir() => Directory.CreateTempSubdirectory("cheque-data-").FullName;

    [Fact]
    public void New_companies_get_their_own_folders_and_names()
    {
        var dir = NewDataDir();
        var a = CompanyStore.Create(dir, "C-Range (PVT) LTD");
        var b = CompanyStore.Create(dir, "C-Range (PVT) LTD");      // same name: still its own folder

        Assert.NotEqual(a.Id, b.Id);
        Assert.Matches("^[a-z0-9-]+$", a.Id);
        Assert.Equal("C-Range (PVT) LTD", CompanyStore.Find(dir, a.Id)!.Name);

        // A folder without data (setup not finished) is not listed, and can be removed
        Assert.Empty(CompanyStore.List(dir));
        CompanyStore.DeleteIfEmpty(a);
        Assert.False(Directory.Exists(a.Folder));
    }

    [Fact]
    public void A_company_with_data_is_listed_and_never_removed_as_empty()
    {
        var dir = NewDataDir();
        var c = CompanyStore.Create(dir, "Acme");
        KeyVault.Create(c.KeyFile, "Admin-Password-1");

        Assert.Single(CompanyStore.List(dir));
        CompanyStore.DeleteIfEmpty(c);
        Assert.True(File.Exists(c.KeyFile));

        CompanyStore.SetName(c.Folder, "Acme Holdings");
        Assert.Equal("Acme Holdings", CompanyStore.List(dir)[0].Name);
    }

    [Fact]
    public void Names_that_could_reach_other_folders_are_refused()
    {
        var dir = NewDataDir();
        Assert.Null(CompanyStore.Find(dir, "..\\secret"));
        Assert.Null(CompanyStore.Find(dir, "../x"));
        Assert.Null(CompanyStore.Find(dir, "C:\\Windows"));
        Assert.False(CompanyStore.IsValidId(""));
    }

    [Fact]
    public void Data_from_an_older_version_moves_into_its_own_company_and_still_opens()
    {
        var dir = NewDataDir();
        const string password = "Admin-Password-1";
        KeyVault.Create(Path.Combine(dir, "cheque.keys"), password);
        var master = KeyVault.UnlockWithPassword(Path.Combine(dir, "cheque.keys"), "admin", password)!;
        DatabaseSetup.Initialize(Path.Combine(dir, "cheque.db"), Convert.ToHexString(master), "Old Company");
        File.WriteAllText(Path.Combine(dir, "last_user.txt"), "admin");
        Directory.CreateDirectory(Path.Combine(dir, "backups"));
        File.WriteAllText(Path.Combine(dir, "backups", "old.cqb"), "x");

        var id = CompanyStore.MigrateLegacy(dir);

        Assert.Equal("main", id);
        Assert.False(File.Exists(Path.Combine(dir, "cheque.db")));
        var c = Assert.Single(CompanyStore.List(dir));
        Assert.True(File.Exists(Path.Combine(c.Folder, "last_user.txt")));
        Assert.True(File.Exists(Path.Combine(c.BackupFolder, "old.cqb")));

        // Same password, same data
        var again = KeyVault.UnlockWithPassword(c.KeyFile, "admin", password)!;
        using var conn = new DbConnectionFactory(c.DbFile).Open(Convert.ToHexString(again));
        Assert.Equal("Old Company", conn.ExecuteScalar<string>("SELECT name FROM company LIMIT 1"));

        // Running it again does nothing
        Assert.Null(CompanyStore.MigrateLegacy(dir));
        Assert.Single(CompanyStore.List(dir));
    }
}
