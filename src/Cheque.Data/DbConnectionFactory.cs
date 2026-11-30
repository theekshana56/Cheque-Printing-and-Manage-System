using Microsoft.Data.Sqlite;


public class DbConnectionFactory
{
    private readonly string _path;
    public DbConnectionFactory(string path) => _path = path;

    // Set by the shared server: the person signed in on this connection. The activity log only accepts
    // entries under this name (see 0017_audit_true_user.sql). Empty on a single PC: no check.
    public string? SessionUser { get; init; }

    // Set by the shared server: that person's role ("admin" or "accountant"). The database itself then refuses
    // Admin-only changes from anyone else (see 0018_change_history.sql). Empty on a single PC: no check.
    public string? SessionRole { get; init; }

    // Set by the shared server for connections that run what client PCs send: commands that could change the
    // database's structure, its key or its protections are refused (see SqlGuard).
    public bool Guarded { get; init; }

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

    private void Prepare(SqliteConnection conn, string keyHex)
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

        var user = string.IsNullOrEmpty(SessionUser) ? null : SessionUser;
        conn.CreateFunction("app_session_user", () => user);
        var role = string.IsNullOrEmpty(SessionRole) ? null : SessionRole;
        conn.CreateFunction("app_session_role", () => role);

        if (Guarded) Cheque.Data.SqlGuard.Attach(conn);     // always last: the setup above needs commands the guard refuses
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