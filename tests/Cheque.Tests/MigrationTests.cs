using Cheque.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

public class MigrationTests
{
    private static string TempDb() => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
    private static readonly string GoodKey = new string('a', 64);
    private static readonly string BadKey = new string('b', 64);

    [Fact]
    public void Migrations_create_tables_and_run_only_once()
    {
        var factory = new DbConnectionFactory(TempDb());
        using var conn = factory.Open(GoodKey);

        Migrator.Run(conn);

        var tables = conn.Query<string>(
            "SELECT name FROM sqlite_master WHERE type='table'").ToList();
        Assert.Contains("company", tables);
        Assert.Contains("app_user", tables);
        Assert.Contains("audit_log", tables);
        Assert.Contains("schema_version", tables);

        var firstCount = conn.ExecuteScalar<int>("SELECT COUNT(*) FROM schema_version");
        Assert.True(firstCount >= 1);

        Migrator.Run(conn);   // second run must change nothing
        var secondCount = conn.ExecuteScalar<int>("SELECT COUNT(*) FROM schema_version");
        Assert.Equal(firstCount, secondCount);
    }

    [Fact]
    public void Database_is_encrypted_and_wrong_key_fails()
    {
        var path = TempDb();
        var factory = new DbConnectionFactory(path);

        using (var conn = factory.Open(GoodKey))
        {
            Migrator.Run(conn);
        }

        // The file must not start with the plain SQLite header text
        var header = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 15);
        Assert.NotEqual("SQLite format 3", header);

        // Right key works
        using (var ok = factory.Open(GoodKey))
            Assert.True(ok.ExecuteScalar<int>("SELECT COUNT(*) FROM schema_version") >= 1);

        // Wrong key fails (already when opening, before any data is read)
        Assert.ThrowsAny<SqliteException>(() =>
        {
            using var bad = factory.Open(BadKey);
            bad.ExecuteScalar<int>("SELECT COUNT(*) FROM schema_version");
        });
    }
}