using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cheque.Core;
using Cheque.Data;
using Cheque.Data.Remote;
using Cheque.Security;
using Cheque.Server;
using Dapper;
using Microsoft.Data.Sqlite;

// The shared server ("the clerk"): its gatekeeper, its activity-log check, and how it runs commands for PCs
public class ServerTests
{
    private static readonly string Key = new('d', 64);
    private static readonly CompanyInfo TestCompany = new("test", "Test Company", Path.GetTempPath());

    private static string NewDb()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        using (var c = new DbConnectionFactory(path).Open(Key)) Migrator.Run(c);
        return path;
    }

    // A connection like the server gives a PC: who is signed in is known, and unsafe commands are refused
    private static Func<IDbConnection> Guarded(string path, string user)
    {
        var factory = new DbConnectionFactory(path) { SessionUser = user, Guarded = true };
        return () => factory.Open(Key);
    }

    [Theory]
    [InlineData("DROP TRIGGER audit_log_no_delete")]
    [InlineData("DROP TABLE payee")]
    [InlineData("CREATE TABLE evil (x)")]
    [InlineData("ALTER TABLE payee ADD COLUMN evil TEXT")]
    [InlineData("PRAGMA rekey = 'abc'")]
    [InlineData("PRAGMA writable_schema = ON")]
    [InlineData("ATTACH DATABASE 'copy.db' AS copy")]
    [InlineData("DELETE FROM schema_version")]
    [InlineData("SELECT load_extension('evil')")]
    public void The_guard_refuses_dangerous_commands(string sql)
    {
        using var c = Guarded(NewDb(), "accountant")();
        Assert.ThrowsAny<SqliteException>(() => c.Execute(sql));
    }

    [Fact]
    public void Normal_work_goes_through_the_guard()
    {
        var open = Guarded(NewDb(), "accountant");
        var payees = new PayeeService(open, "accountant");

        payees.Add(new Payee { Name = "Guarded Payee" });

        Assert.Single(payees.Search("Guarded", false));
        using var c = open();
        Assert.True(new AuditWriter(c).Verify().Ok);
        Assert.NotEmpty(c.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'"));   // the database viewer
    }

    [Fact]
    public void Nobody_can_write_the_log_under_another_name()
    {
        var path = NewDb();
        using (var c = Guarded(path, "accountant")())
        {
            Assert.ThrowsAny<SqliteException>(() => new AuditWriter(c).Write("admin", "PAYEE_ADDED", "pretending"));
            new AuditWriter(c).Write("accountant", "PAYEE_ADDED", "honest");
        }

        // On a single PC there is no signed-in name on the connection: nothing changes
        using var local = new DbConnectionFactory(path).Open(Key);
        new AuditWriter(local).Write("admin", "LOGIN");
        Assert.True(new AuditWriter(local).Verify().Ok);
    }

    [Fact]
    public void The_relay_returns_every_kind_of_value_exactly()
    {
        using var conn = new DbConnectionFactory(NewDb()) { SessionUser = "admin", Guarded = true }.Open(Key);
        using var s = new DbSession("c1", "t1", conn);

        var values = new List<SqlParam>
        {
            new("@i", RemoteValue.ToJson(42L)),
            new("@r", RemoteValue.ToJson(1.5)),
            new("@s", RemoteValue.ToJson("hello")),
            new("@b", RemoteValue.ToJson(new byte[] { 1, 2, 3 })),
            new("@n", null)
        };
        var reply = OverTheWire(SqlRelay.Execute(s, new ExecRequest("c1", "SELECT @i AS i, @r AS r, @s AS s, @b AS b, @n AS n", OverTheWire(values), "reader")));

        var set = Assert.Single(reply.Sets!);
        Assert.Equal(new[] { "i", "r", "s", "b", "n" }, set.Columns);
        var row = Assert.Single(set.Rows);
        Assert.Equal(42L, RemoteValue.FromJson(row[0]));
        Assert.Equal(1.5, RemoteValue.FromJson(row[1]));
        Assert.Equal("hello", RemoteValue.FromJson(row[2]));
        Assert.Equal(new byte[] { 1, 2, 3 }, (byte[])RemoteValue.FromJson(row[3])!);
        Assert.Null(RemoteValue.FromJson(row[4]));
    }

    [Fact]
    public void The_relay_saves_counts_and_cancels_like_a_normal_connection()
    {
        using var conn = new DbConnectionFactory(NewDb()) { SessionUser = "admin", Guarded = true }.Open(Key);
        using var s = new DbSession("c1", "t1", conn);
        List<SqlParam> P(string k) => new() { new("@k", RemoteValue.ToJson(k)), new("@v", RemoteValue.ToJson("1")) };
        const string insert = "INSERT INTO app_setting (setting_key, setting_value) VALUES (@k, @v)";
        const string count = "SELECT COUNT(*) FROM app_setting WHERE setting_key LIKE 'test.%'";

        Assert.Equal(1, SqlRelay.Execute(s, new ExecRequest("c1", insert, P("test.a"), "nonquery")).Affected);
        Assert.Equal(1L, RemoteValue.FromJson(OverTheWire(SqlRelay.Execute(s, new ExecRequest("c1", count, new(), "scalar"))).Scalar));

        // A cancelled transaction leaves nothing behind
        SqlRelay.Begin(s, deferred: false);
        SqlRelay.Execute(s, new ExecRequest("c1", insert, P("test.b"), "nonquery"));
        SqlRelay.Rollback(s);
        Assert.Equal(1L, RemoteValue.FromJson(SqlRelay.Execute(s, new ExecRequest("c1", count, new(), "scalar")).Scalar));

        // The same database error as on one PC (19 = already exists), so the program shows the same message
        var ex = Assert.Throws<SqliteException>(() => SqlRelay.Execute(s, new ExecRequest("c1", insert, P("test.a"), "nonquery")));
        Assert.Equal(19, ex.SqliteErrorCode);
    }

    // A connection like the server gives a PC, with the person's role
    private static Func<IDbConnection> GuardedAs(string path, string user, string role)
    {
        var factory = new DbConnectionFactory(path) { SessionUser = user, SessionRole = role, Guarded = true };
        return () => factory.Open(Key);
    }

    [Fact]
    public void An_accountant_cannot_change_Admin_settings_even_by_hand()
    {
        var path = NewDb();
        using (var c = GuardedAs(path, "nimal", KeyVault.AccountantRole)())
        {
            Assert.ThrowsAny<SqliteException>(() => c.Execute(
                "INSERT INTO app_setting (setting_key, setting_value) VALUES ('voids_per_day', '99')"));
            Assert.ThrowsAny<SqliteException>(() => c.Execute(
                "INSERT INTO app_setting (setting_key, setting_value) VALUES ('email.smtp_host', 'evil.example')"));
            Assert.ThrowsAny<SqliteException>(() => c.Execute(
                "INSERT INTO user_profile (user_name, updated_by, updated_at) VALUES ('admin', 'nimal', 'now')"));

            // Their own things still work
            c.Execute("INSERT INTO app_setting (setting_key, setting_value) VALUES ('find_searches:nimal', '[]')");
            c.Execute("INSERT INTO user_profile (user_name, updated_by, updated_at) VALUES ('nimal', 'nimal', 'now')");
        }

        // The Admin can
        using var a = GuardedAs(path, "admin", KeyVault.AdminRole)();
        a.Execute("INSERT INTO app_setting (setting_key, setting_value) VALUES ('voids_per_day', '5')");
    }

    [Fact]
    public void Every_change_is_kept_in_the_change_history_and_it_cannot_be_faked_or_erased()
    {
        var path = NewDb();
        var open = GuardedAs(path, "nimal", KeyVault.AccountantRole);
        var payees = new PayeeService(open, "nimal");
        var id = payees.Add(new Payee { Name = "ABC Traders" });

        // A change made "by hand", without the program writing anything into the activity log
        using var c = open();
        c.Execute("UPDATE payee SET name = 'XYZ Traders' WHERE id = @id", new { id });

        var rows = c.Query<(string User, string Action, string Details)>(
            "SELECT user_name, action, details FROM change_log WHERE table_name = 'payee' ORDER BY id").ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal("nimal", r.User));
        Assert.Equal("CHANGE", rows[1].Action);
        Assert.Contains("XYZ Traders", rows[1].Details);

        Assert.ThrowsAny<SqliteException>(() => c.Execute("DELETE FROM change_log"));
        Assert.ThrowsAny<SqliteException>(() => c.Execute("UPDATE change_log SET user_name = 'admin'"));
        Assert.ThrowsAny<SqliteException>(() => c.Execute(
            "INSERT INTO change_log (at, user_name, table_name, action) VALUES ('now', 'admin', 'payee', 'ADD')"));
    }

    [Fact]
    public void The_mail_password_is_never_written_into_the_change_history()
    {
        using var c = new DbConnectionFactory(NewDb()).Open(Key);
        c.Execute("INSERT INTO app_setting (setting_key, setting_value) VALUES ('email.smtp_password', 'v1:secret-value')");
        var details = c.ExecuteScalar<string>("SELECT details FROM change_log WHERE row_id = 'email.smtp_password'");
        Assert.DoesNotContain("secret", details);
    }

    [Fact]
    public void On_the_server_only_the_Admin_can_delete_a_draft()
    {
        var path = NewDb();
        using (var local = new DbConnectionFactory(path).Open(Key))
            local.Execute(@"INSERT INTO bank_account (bank_name, account_name, created_at) VALUES ('Bank', 'Company', 'now');
                            INSERT INTO cheque_book (bank_account_id, first_number, last_number, created_at) VALUES (1, 1, 10, 'now');
                            INSERT INTO cheque (cheque_book_id, cheque_number, created_by, created_at) VALUES (1, 1, 'nimal', 'now');");

        using (var c = GuardedAs(path, "nimal", KeyVault.AccountantRole)())
            Assert.ThrowsAny<SqliteException>(() => c.Execute("DELETE FROM cheque WHERE id = 1"));

        using var a = GuardedAs(path, "admin", KeyVault.AdminRole)();
        a.Execute("DELETE FROM cheque WHERE id = 1");
        Assert.Equal(0L, a.ExecuteScalar<long>("SELECT COUNT(*) FROM cheque"));
    }

    [Fact]
    public void The_list_of_wrong_attempts_cannot_grow_without_end()
    {
        var limiter = new LoginLimiter();
        for (var i = 0; i < LoginLimiter.MaxKept + 500; i++) limiter.RecordFailure("user" + i, "10.0.0." + (i % 250));
        Assert.Equal(LoginLimiter.MaxKept, limiter.Count);
    }

    [Fact]
    public void Wrong_passwords_lock_out_the_person_and_the_PC()
    {
        var limiter = new LoginLimiter();
        for (var i = 0; i < 3; i++) limiter.RecordFailure("accountant", "10.0.0.5");

        Assert.True(limiter.SecondsLocked("accountant", "10.0.0.9") > 0);    // same person, other PC
        Assert.True(limiter.SecondsLocked("admin", "10.0.0.5") > 0);         // same PC, other person
        Assert.Equal(0, limiter.SecondsLocked("admin", "10.0.0.9"));

        // After the right password the attempts go into the activity log and the count starts again
        Assert.Equal(3, limiter.TakeFailures("accountant").Count);
        Assert.Equal(0, limiter.SecondsLocked("accountant", "10.0.0.9"));
    }

    [Fact]
    public void A_ticket_works_only_from_its_own_PC_and_ends_cleanly()
    {
        var tickets = new Tickets();
        var master = RandomNumberGenerator.GetBytes(32);
        var t = tickets.Issue(TestCompany, "accountant", KeyVault.AccountantRole, "Nimal", master, "10.0.0.5", "PC-2", false);

        Assert.NotNull(tickets.Find(t.Id, "10.0.0.5"));
        Assert.Null(tickets.Find(t.Id, "10.0.0.6"));
        Assert.Null(tickets.Find("made-up", "10.0.0.5"));

        tickets.End(t.Id);
        Assert.Null(tickets.Find(t.Id, "10.0.0.5"));
        Assert.All(master, b => Assert.Equal(0, b));      // the key was wiped from memory
    }

    [Fact]
    public void A_quiet_PC_is_signed_out()
    {
        var tickets = new Tickets(TimeSpan.FromMilliseconds(1));
        var t = tickets.Issue(TestCompany, "admin", KeyVault.AdminRole, "Admin", new byte[32], "10.0.0.5", "PC-1", false);
        Thread.Sleep(30);
        Assert.Single(tickets.Sweep());
        Assert.Null(tickets.Find(t.Id, "10.0.0.5"));
    }

    [Fact]
    public void The_pairing_code_is_readable_and_tied_to_the_certificate()
    {
        var cert = RandomNumberGenerator.GetBytes(600);
        var code = PairingCode.From(cert);

        Assert.Matches(new Regex("^[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}$"), code);
        Assert.Equal(code, PairingCode.From(cert));
        Assert.True(PairingCode.Matches(code.Replace("-", "").ToLowerInvariant(), cert));
        Assert.False(PairingCode.Matches(code, RandomNumberGenerator.GetBytes(600)));
    }

    [Fact]
    public void The_field_key_reads_values_but_is_not_the_database_key()
    {
        var master = RandomNumberGenerator.GetBytes(32);
        var fieldKey = FieldCrypto.FieldKeyFor(master);

        Assert.NotEqual(master, fieldKey);
        Assert.Equal("1234567890", FieldCrypto.UnprotectWithFieldKey(FieldCrypto.Protect("1234567890", master), fieldKey));
        Assert.Equal("1234567890", FieldCrypto.Unprotect(FieldCrypto.ProtectWithFieldKey("1234567890", fieldKey), master));
    }

    [Fact]
    public void The_newest_database_change_is_known()
        => Assert.EndsWith("0028_handwritten_cheques.sql", Migrator.LatestScript());

    // Sends a value through JSON and back, as it really travels between the server and a PC
    private static T OverTheWire<T>(T value)
        => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, RemoteProtocol.Json), RemoteProtocol.Json)!;
}
