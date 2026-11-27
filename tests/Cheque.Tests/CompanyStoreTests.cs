using Cheque.Data;
using Cheque.Security;
using Dapper;

// Company files: each company is one .chq file with its own users, like a QuickBooks company file
public class CompanyStoreTests
{
    private static string NewDir() => Directory.CreateTempSubdirectory("cheque-data-").FullName;

    [Fact]
    public void A_company_file_and_its_helper_files_sit_side_by_side()
    {
        var c = CompanyFiles.FromFile(Path.Combine(NewDir(), "C-Range (PVT) LTD"));

        Assert.EndsWith("C-Range (PVT) LTD.chq", c.File);
        Assert.Equal("C-Range (PVT) LTD", c.Name);
        Assert.Equal(c.File + ".keys", c.KeyFile);
        Assert.Equal(c.File + ".nd", c.NdFile);
        Assert.EndsWith("C-Range (PVT) LTD backups", c.BackupFolder);
        Assert.False(CompanyFiles.Exists(c));

        // The same file always gets the same id on this PC
        Assert.Equal(c.Id, CompanyFiles.FromFile(c.File.ToUpperInvariant()).Id);
    }

    [Fact]
    public void Network_locations_are_recognised()
    {
        Assert.True(CompanyFiles.IsNetworkPath(@"\\MAINPC\Cheque Company Files\C-Range.chq"));
        Assert.False(CompanyFiles.IsNetworkPath(Path.Combine(Path.GetTempPath(), "x.chq")));
    }

    [Fact]
    public void Shared_companies_keep_their_id_and_get_an_nd_file()
    {
        var dataDir = NewDir();
        var file = Path.Combine(NewDir(), "Acme.chq");
        KeyVault.Create(file + ".keys", "Admin-Password-1");

        var a = SharedCompanies.Register(dataDir, file);
        var again = SharedCompanies.Register(dataDir, file);
        Assert.Equal(a.Id, again.Id);
        Assert.True(SharedCompanies.IsShared(dataDir, file));
        Assert.Equal(a.Id, Assert.Single(SharedCompanies.List(dataDir)).Id);

        NdFile.Write(a, new NdInfo("MAINPC", new List<string> { "192.168.1.25" }, 48620, "ABC123", a.Id));
        var nd = NdFile.Read(a.NdFile)!;
        Assert.Equal("MAINPC", nd.Machine);
        Assert.Equal(a.Id, nd.Company);
        Assert.Equal("192.168.1.25", Assert.Single(nd.Addresses));
    }

    [Fact]
    public void A_shared_company_whose_file_is_gone_is_not_offered()
    {
        var dataDir = NewDir();
        SharedCompanies.Register(dataDir, Path.Combine(NewDir(), "Gone.chq"));
        Assert.Empty(SharedCompanies.List(dataDir));
    }

    [Fact]
    public void Data_from_an_older_version_becomes_a_company_file_that_still_opens()
    {
        var dataDir = NewDir();
        const string password = "Admin-Password-1";
        KeyVault.Create(Path.Combine(dataDir, "cheque.keys"), password);
        var master = KeyVault.UnlockWithPassword(Path.Combine(dataDir, "cheque.keys"), "admin", password)!;
        DatabaseSetup.Initialize(Path.Combine(dataDir, "cheque.db"), Convert.ToHexString(master), "Old Company");
        File.WriteAllText(Path.Combine(dataDir, "last_user.txt"), "admin");

        var made = CompanyFiles.MigrateOldLayouts(dataDir);

        var file = Assert.Single(made);
        Assert.False(File.Exists(Path.Combine(dataDir, "cheque.db")));
        try
        {
            var c = CompanyFiles.FromFile(file);
            Assert.True(File.Exists(c.KeyFile));
            Assert.True(File.Exists(Path.Combine(CompanyFiles.NotesFolder(dataDir, c.Id), "last_user.txt")));

            // Same password, same data
            var again = KeyVault.UnlockWithPassword(c.KeyFile, "admin", password)!;
            using (var conn = new DbConnectionFactory(c.DbFile).Open(Convert.ToHexString(again)))
                Assert.Equal("Old Company", conn.ExecuteScalar<string>("SELECT name FROM company LIMIT 1"));

            // Running it again does nothing
            Assert.Empty(CompanyFiles.MigrateOldLayouts(dataDir));
        }
        finally
        {
            // The test made a real company file in the shared Company Files folder: remove it again
            foreach (var f in new[] { file, file + ".keys", file + "-wal", file + "-shm" })
                try { File.Delete(f); } catch { }
        }
    }
}
