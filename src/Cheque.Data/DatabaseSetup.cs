using Dapper;

namespace Cheque.Data;

public static class DatabaseSetup
{
    // First run: create the encrypted database, tables, company, users and the first log entry
    public static void Initialize(string dbPath, string keyHex, string companyName)
    {
        using var conn = new DbConnectionFactory(dbPath).Open(keyHex);
        Migrator.Run(conn);

        conn.Execute("INSERT INTO company (name) VALUES (@companyName)", new { companyName });
        conn.Execute("INSERT INTO app_user (username, role) VALUES ('admin','admin'), ('accountant','accountant')");

        new AuditWriter(conn).Write("admin", "SETUP_COMPLETED", companyName);
    }

    // After a successful login: apply any new migrations (app upgrades),
    // copy earlier failed attempts into the log, then record the login.
    public static void OnLogin(string dbPath, string keyHex, string userName,
                               IEnumerable<(string At, string User)> failedAttempts)
    {
        using var conn = new DbConnectionFactory(dbPath).Open(keyHex);
        Migrator.Run(conn);

        var audit = new AuditWriter(conn);
        foreach (var f in failedAttempts)
            audit.Write(f.User, "LOGIN_FAILED", "Wrong password at " + f.At + " (UTC)");
        audit.Write(userName, "LOGIN");
    }

    // Write one entry to the log (used by the recovery-key reset)
    public static void Audit(string dbPath, string keyHex, string userName, string action,
                             string? details = null,
                             IEnumerable<(string At, string User)>? failedAttempts = null)
    {
        using var conn = new DbConnectionFactory(dbPath).Open(keyHex);
        var audit = new AuditWriter(conn);
        foreach (var f in failedAttempts ?? Enumerable.Empty<(string At, string User)>())
            audit.Write(f.User, "LOGIN_FAILED", "Wrong password at " + f.At + " (UTC)");
        audit.Write(userName, action, details);
    }
}