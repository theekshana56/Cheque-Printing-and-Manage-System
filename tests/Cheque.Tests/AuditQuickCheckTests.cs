using Cheque.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

public class AuditQuickCheckTests
{
    private static SqliteConnection NewDb()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var conn = new DbConnectionFactory(path).Open(new string('a', 64));
        Migrator.Run(conn);
        return conn;
    }

    // Someone with the database key working around the program: the log's protection rules are removed first
    private static void Tamper(SqliteConnection conn, string sql)
    {
        conn.Execute("DROP TRIGGER IF EXISTS audit_log_no_update; DROP TRIGGER IF EXISTS audit_log_no_delete;");
        conn.Execute(sql);
    }

    private static void Add(AuditWriter w, int count)
    {
        for (var i = 0; i < count; i++) w.Write("Nimal", "CHEQUE_PRINTED", $"#{i:D6}");
    }

    [Fact]
    public void The_quick_check_agrees_with_the_full_check_on_an_untouched_log()
    {
        using var conn = NewDb();
        var w = new AuditWriter(conn);
        Assert.True(w.VerifyQuick().Ok);           // empty log
        Add(w, 5);
        Assert.True(w.VerifyQuick().Ok);           // first time: full check
        Add(w, 3);
        Assert.True(w.VerifyQuick().Ok);           // only the 3 new ones
        Assert.True(w.VerifyQuick().Ok);           // nothing new
    }

    [Fact]
    public void A_changed_new_entry_is_found_by_the_quick_check()
    {
        using var conn = NewDb();
        var w = new AuditWriter(conn);
        Add(w, 4);
        Assert.True(w.VerifyQuick().Ok);
        Add(w, 3);                                  // ids 5, 6, 7

        Tamper(conn, "UPDATE audit_log SET details = 'changed' WHERE id = 6");
        var result = w.VerifyQuick();
        Assert.False(result.Ok);
        Assert.Equal(6L, result.BrokenAtId);
    }

    [Fact]
    public void A_changed_or_removed_last_checked_entry_makes_it_check_everything()
    {
        using var conn = NewDb();
        var w = new AuditWriter(conn);
        Add(w, 4);
        Assert.True(w.VerifyQuick().Ok);            // remembers entry 4

        Tamper(conn, "UPDATE audit_log SET details = 'changed' WHERE id = 4");
        var changed = w.VerifyQuick();
        Assert.False(changed.Ok);
        Assert.Equal(4L, changed.BrokenAtId);

        using var conn2 = NewDb();
        var w2 = new AuditWriter(conn2);
        Add(w2, 4);
        Assert.True(w2.VerifyQuick().Ok);
        Tamper(conn2, "DELETE FROM audit_log WHERE id = 4");   // the newest entry removed
        Add(w2, 1);                                            // a new entry chained to entry 3
        Assert.True(w2.Verify().Ok == w2.VerifyQuick().Ok);    // both answers agree
    }

    [Fact]
    public void An_old_entry_changed_later_is_found_once_a_full_check_runs()
    {
        using var conn = NewDb();
        var w = new AuditWriter(conn);
        Add(w, 5);
        Assert.True(w.VerifyQuick().Ok);

        Tamper(conn, "UPDATE audit_log SET details = 'changed' WHERE id = 2");
        AuditWriter.ForgetChecks();                // as after the program restarts, or every few hours
        var result = w.VerifyQuick();
        Assert.False(result.Ok);
        Assert.Equal(2L, result.BrokenAtId);
        Assert.False(w.Verify().Ok);               // the full check on the Activity log page always finds it
    }
}
