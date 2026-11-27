using Cheque.Core;
using Cheque.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

// Several people using the same database at the same time (the first step towards the shared server)
public class SharedDatabaseTests
{
    private static readonly string Key = new('c', 64);

    private static (string Path, Func<System.Data.IDbConnection> Open) NewDb()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".db");
        var factory = new DbConnectionFactory(path);
        using (var c = factory.Open(Key)) Migrator.Run(c);
        return (path, () => factory.Open(Key));
    }

    [Fact]
    public void The_database_uses_WAL_mode()
    {
        var db = NewDb();
        using var c = db.Open();
        Assert.Equal("wal", c.ExecuteScalar<string>("PRAGMA journal_mode;"));
    }

    [Fact]
    public void Someone_can_save_while_someone_else_is_reading()
    {
        var db = NewDb();
        var payees = new PayeeService(db.Open, "accountant");
        payees.Add(new Payee { Name = "First Payee" });

        // Person A is in the middle of reading
        using var reader = (SqliteConnection)db.Open();
        using var readTx = reader.BeginTransaction(deferred: true);
        Assert.Equal(1L, reader.ExecuteScalar<long>("SELECT COUNT(*) FROM payee", transaction: readTx));

        // Person B saves at the same moment: this must not wait for A or fail
        var started = DateTime.UtcNow;
        payees.Add(new Payee { Name = "Second Payee" });
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));

        // A still sees the same picture until A's read is finished
        Assert.Equal(1L, reader.ExecuteScalar<long>("SELECT COUNT(*) FROM payee", transaction: readTx));
        readTx.Commit();
        Assert.Equal(2L, reader.ExecuteScalar<long>("SELECT COUNT(*) FROM payee"));
    }

    [Fact]
    public async Task Many_people_saving_at_once_all_get_saved_and_the_log_stays_whole()
    {
        var db = NewDb();
        const int people = 4, each = 10;

        var work = Enumerable.Range(0, people).Select(p => Task.Run(() =>
        {
            var payees = new PayeeService(db.Open, "user" + p);
            for (var i = 0; i < each; i++)
                payees.Add(new Payee { Name = $"Payee {p}-{i}" });
        }));
        await Task.WhenAll(work);

        using var c = db.Open();
        Assert.Equal((long)(people * each), c.ExecuteScalar<long>("SELECT COUNT(*) FROM payee"));
        Assert.Equal((long)(people * each), c.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'PAYEE_ADDED'"));
        Assert.True(new AuditWriter(c).Verify().Ok);     // the tamper-proof chain is unbroken
    }

    [Fact]
    public void Restoring_moves_the_old_WAL_files_aside()
    {
        var dir = Directory.CreateTempSubdirectory("cheque-test-").FullName;
        var db = System.IO.Path.Combine(dir, "cheque.db");
        var keys = System.IO.Path.Combine(dir, "cheque.keys");
        File.WriteAllBytes(keys, new byte[] { 1, 2, 3 });
        using (var c = new DbConnectionFactory(db).Open(Key))
        {
            Migrator.Run(c);
            new AuditWriter(c).Write("admin", "LOGIN");
        }
        var zip = System.IO.Path.Combine(dir, "backup.cqb");
        new BackupService(db, keys, Key, "admin").CreateBackup(zip);

        // A live folder where the old database left its WAL files behind
        var live = System.IO.Path.Combine(dir, "live");
        Directory.CreateDirectory(live);
        var liveDb = System.IO.Path.Combine(live, "cheque.db");
        File.WriteAllText(liveDb, "old database");
        File.WriteAllText(liveDb + "-wal", "old wal");
        File.WriteAllText(liveDb + "-shm", "old shm");

        BackupService.Restore(zip, live);

        Assert.False(File.Exists(liveDb + "-wal"));
        Assert.False(File.Exists(liveDb + "-shm"));
        Assert.Single(Directory.GetFiles(live, "cheque.db.before-restore-*-wal"));

        // And the restored database opens and is whole
        using var restored = new DbConnectionFactory(liveDb).Open(Key);
        Assert.True(new AuditWriter(restored).Verify().Ok);
    }
}
