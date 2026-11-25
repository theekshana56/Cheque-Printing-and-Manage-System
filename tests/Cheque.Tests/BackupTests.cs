using System.IO.Compression;
using Cheque.Data;
using Dapper;
using Xunit;

public class BackupTests
{
    private static readonly string Key = new('b', 64);
    private static readonly byte[] KeyFileBytes = { 1, 2, 3, 4 };

    private static (string Dir, string Db, BackupService Svc) Setup()
    {
        var dir = Directory.CreateTempSubdirectory("cheque-test-").FullName;
        var db = Path.Combine(dir, "cheque.db");
        var keys = Path.Combine(dir, "cheque.keys");
        File.WriteAllBytes(keys, KeyFileBytes);

        using (var c = new DbConnectionFactory(db).Open(Key))
        {
            Migrator.Run(c);
            new AuditWriter(c).Write("accountant", "LOGIN");
        }
        return (dir, db, new BackupService(db, keys, Key, "admin"));
    }

    [Fact]
    public void A_backup_restores_to_a_working_database_with_the_same_data()
    {
        var s = Setup();
        var zip = Path.Combine(s.Dir, "backup.cqb");

        var info = s.Svc.CreateBackup(zip);
        Assert.Equal(1L, info.LogEntries);
        Assert.Equal(1L, BackupService.Inspect(zip).LogEntries);

        var target = Path.Combine(s.Dir, "restored");
        BackupService.Restore(zip, target);

        using (var restored = new DbConnectionFactory(Path.Combine(target, "cheque.db")).Open(Key))
        {
            Assert.Equal(1L, restored.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log"));
            Assert.True(new AuditWriter(restored).Verify().Ok);
        }
        Assert.Equal(KeyFileBytes, File.ReadAllBytes(Path.Combine(target, "cheque.keys")));

        // The live system recorded that a backup was made
        using var live = new DbConnectionFactory(s.Db).Open(Key);
        Assert.Equal(2L, live.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log"));
    }

    [Fact]
    public void A_damaged_backup_is_refused()
    {
        var s = Setup();
        var zip = Path.Combine(s.Dir, "backup.cqb");
        s.Svc.CreateBackup(zip);

        using (var z = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            z.GetEntry("cheque.db")!.Delete();
            using var w = z.CreateEntry("cheque.db").Open();
            w.Write(new byte[] { 9, 9, 9 });
        }

        Assert.Throws<InvalidDataException>(() => BackupService.Inspect(zip));
    }

    [Fact]
    public void A_file_that_is_not_a_backup_is_refused()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".cqb");
        File.WriteAllText(path, "this is not a backup");
        Assert.Throws<InvalidDataException>(() => BackupService.Inspect(path));
    }

    [Fact]
    public void Restoring_keeps_the_old_files_instead_of_deleting_them()
    {
        var s = Setup();
        var zip = Path.Combine(s.Dir, "backup.cqb");
        s.Svc.CreateBackup(zip);

        var live = Path.Combine(s.Dir, "live");
        Directory.CreateDirectory(live);
        File.WriteAllText(Path.Combine(live, "cheque.db"), "old database");
        File.WriteAllText(Path.Combine(live, "cheque.keys"), "old keys");

        var setAside = BackupService.Restore(zip, live);

        Assert.Equal(2, setAside.Length);
        Assert.Contains(setAside, p => File.ReadAllText(p) == "old database");
        Assert.Contains(setAside, p => File.ReadAllText(p) == "old keys");
        Assert.Equal(KeyFileBytes, File.ReadAllBytes(Path.Combine(live, "cheque.keys")));
    }

    [Fact]
    public void The_log_seal_counts_entries_and_shows_the_latest_hash()
    {
        var x = TestEnv.Create();
        using (var c = x.Open())
        {
            new AuditWriter(c).Write("accountant", "LOGIN");
            new AuditWriter(c).Write("accountant", "LOGOUT");
        }

        var seal = new LogSealService(x.Open).Get();

        using var check = x.Open();
        var last = check.ExecuteScalar<string>("SELECT hash FROM audit_log ORDER BY id DESC LIMIT 1");
        Assert.True(seal.Entries >= 2);
        Assert.Equal(last, seal.LastHash);
        Assert.True(seal.Ok);
        Assert.Equal(19, seal.Code.Length);      // four groups of four, three dashes
    }

    [Fact]
    public void Last_backup_time_is_read_from_the_log()
    {
        var x = TestEnv.Create();
        using (var c = x.Open()) Assert.Null(BackupService.LastBackupUtc(c));

        using (var c = x.Open()) new AuditWriter(c).Write("admin", "BACKUP_CREATED", "x.cqb");

        using (var c = x.Open())
        {
            var t = BackupService.LastBackupUtc(c);
            Assert.NotNull(t);
            Assert.True(DateTime.UtcNow - t!.Value < TimeSpan.FromMinutes(1));
        }
    }

    [Fact]
    public void Home_reminds_until_a_backup_exists()
    {
        var x = TestEnv.Create();
        var dash = new DashboardService(x.Open, "admin");
        Assert.Contains("No backup", dash.Load(false).BackupReminder);

        using (var c = x.Open()) new AuditWriter(c).Write("admin", "BACKUP_CREATED");
        Assert.Null(dash.Load(false).BackupReminder);
    }

    [Fact]
    public void An_old_seal_still_matches_and_a_wrong_one_does_not()
    {
        var x = TestEnv.Create();
        using (var c = x.Open())
        {
            var audit = new AuditWriter(c);
            audit.Write("u", "LOGIN");
            audit.Write("u", "LOGOUT");
        }
        var svc = new LogSealService(x.Open);
        var old = svc.Get();

        using (var c = x.Open()) new AuditWriter(c).Write("u", "LOGIN");   // the log grows afterwards

        Assert.True(svc.Matches(old.Entries, old.Code));
        Assert.False(svc.Matches(old.Entries, "0000-0000-0000-0000"));
        Assert.False(svc.Matches(old.Entries + 50, old.Code));
    }
}