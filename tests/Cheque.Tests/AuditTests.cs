using Cheque.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

public class AuditTests
{
    private static SqliteConnection NewDb()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var conn = new DbConnectionFactory(path).Open(new string('a', 64));
        Migrator.Run(conn);
        return conn;
    }

    private static AuditWriter ThreeEntries(SqliteConnection conn)
    {
        var w = new AuditWriter(conn);
        w.Write("Nimal", "CHEQUE_PRINTED", "#004512 Rs. 250,000 ABC Traders");
        w.Write("Nimal", "CHEQUE_VOIDED", "#004513 wrong amount");
        w.Write("Nimal", "CHEQUE_REPRINTED", "#004512 printer jam");
        return w;
    }

    [Fact]
    public void Untouched_log_verifies()
    {
        using var conn = NewDb();
        var w = ThreeEntries(conn);
        var result = w.Verify();
        Assert.True(result.Ok);
    }

    [Fact]
    public void Edited_row_is_detected()
    {
        using var conn = NewDb();
        var w = ThreeEntries(conn);

        conn.Execute("UPDATE audit_log SET details = 'hacked' WHERE id = 2");

        var result = w.Verify();
        Assert.False(result.Ok);
        Assert.Equal(2L, result.BrokenAtId);
    }

    [Fact]
    public void Deleted_row_is_detected()
    {
        using var conn = NewDb();
        var w = ThreeEntries(conn);

        conn.Execute("DELETE FROM audit_log WHERE id = 2");

        var result = w.Verify();
        Assert.False(result.Ok);
        Assert.Equal(3L, result.BrokenAtId);
    }
}