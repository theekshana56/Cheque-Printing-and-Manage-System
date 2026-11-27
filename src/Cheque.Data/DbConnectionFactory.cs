using Microsoft.Data.Sqlite;


public class DbConnectionFactory
{
    private readonly string _path;
    public DbConnectionFactory(string path) => _path = path;

    public SqliteConnection Open(string keyHex)   // 64 hex characters
    {
        SQLitePCL.Batteries_V2.Init();
        // Default Timeout: a command waits up to 30 s for another user to finish saving, instead of failing at once
        var conn = new SqliteConnection($"Data Source={_path};Pooling=False;Default Timeout=30");
        conn.Open();
        try
        {
            Prepare(conn, keyHex);
        }
        catch
        {
            conn.Dispose();     // a wrong key or a damaged file: don't leave the file held open
            throw;
        }
        return conn;
    }

    private static void Prepare(SqliteConnection conn, string keyHex)
    {
        // The key must be the very first thing sent to an encrypted database
        Run(conn, $"PRAGMA key = \"x'{keyHex}'\";");
        Run(conn, "PRAGMA foreign_keys = ON;");
        Run(conn, $"PRAGMA busy_timeout = {BusyWaitMs};");

        // WAL: people can keep reading while someone saves, and saves from several people queue up safely.
        // It is remembered inside the file, so this only really changes something the first time.
        using (var wal = conn.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode;";
            if (!string.Equals(wal.ExecuteScalar() as string, "wal", StringComparison.OrdinalIgnoreCase))
            {
                wal.CommandText = "PRAGMA journal_mode = WAL;";
                wal.ExecuteScalar();
            }
        }
    }

    // How long SQLite itself waits when the database is busy (milliseconds)
    public const int BusyWaitMs = 10_000;

    // The extra files SQLite keeps next to the database in WAL mode. They belong to the database:
    // when it is moved, restored or deleted, these must go with it.
    public static string[] CompanionFiles(string dbPath) => new[] { dbPath + "-wal", dbPath + "-shm" };

    private static void Run(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}