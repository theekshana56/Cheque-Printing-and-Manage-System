using System.Data;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Cheque.Core;
using Cheque.Data;
using Cheque.Data.Remote;
using Cheque.Security;
using Cheque.Server;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;

// A real Cheque System Server started on this PC, used by the tests below like a client PC would use it
public sealed class LiveServer : IAsyncLifetime
{
    public const string AdminPassword = "Admin-Password-1";
    public const string SecondPassword = "Second-Admin-Pass-2";
    public CompanyInfo Second = null!;

    public ServerPaths Paths = null!;
    public CompanyInfo Company = null!;
    public X509Certificate2 Certificate = null!;
    public byte[] Master = null!;
    public int Port;
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        Paths = new ServerPaths(Directory.CreateTempSubdirectory("cheque-server-").FullName);
        var files = Directory.CreateTempSubdirectory("cheque-company-files-").FullName;
        Company = SharedCompanies.Register(Paths.DataDir, Path.Combine(files, "Test Company.chq"));
        KeyVault.Create(Company.KeyFile, AdminPassword);
        Master = KeyVault.UnlockWithPassword(Company.KeyFile, "admin", AdminPassword)!;
        DatabaseSetup.Initialize(Company.DbFile, Convert.ToHexString(Master), "Test Company");

        // A second company with its own Admin and password (like a second QuickBooks company file)
        Second = SharedCompanies.Register(Paths.DataDir, Path.Combine(files, "Second Company.chq"));
        KeyVault.Create(Second.KeyFile, SecondPassword);
        var m2 = KeyVault.UnlockWithPassword(Second.KeyFile, "admin", SecondPassword)!;
        DatabaseSetup.Initialize(Second.DbFile, Convert.ToHexString(m2), "Second Company");

        Certificate = ServerCertificate.LoadOrCreate(Paths.CertFile);
        Port = FreePort();
        _app = ServerHost.Build(Paths, Port, Certificate, IPAddress.Loopback);
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    public ServerClient NewClient()
        => new(new ServerLink("127.0.0.1", Port, ServerLink.PinOf(Certificate.RawData), "TEST-SERVER"));

    public (ServerClient Client, LoginReply Login) SignIn(string user, string password)
    {
        var client = NewClient();
        return (client, client.Login(Company.Id, user, password));
    }

    // A new accountant who has already chosen their own password
    public (ServerClient Client, LoginReply Login, string Name) NewAccountant()
    {
        var name = "acct" + Guid.NewGuid().ToString("N")[..8];
        var (admin, _) = SignIn("admin", AdminPassword);
        admin.AddUser(name, "Test " + name, "Temp-Pass-123");

        var (client, _) = SignIn(name, "Temp-Pass-123");
        client.NewPassword("Own-Password-123");
        client.Logout();
        var (again, login) = SignIn(name, "Own-Password-123");
        return (again, login, name);
    }

    public static Func<IDbConnection> Remote(ServerClient client) => () =>
    {
        var c = new RemoteDbConnection(client);
        c.Open();
        return c;
    };

    public Func<IDbConnection> Local()
    {
        var factory = new DbConnectionFactory(Company.DbFile);
        var hex = Convert.ToHexString(Master);
        return () => factory.Open(hex);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}

public class RemoteEndToEndTests : IClassFixture<LiveServer>
{
    private readonly LiveServer _s;

    public RemoteEndToEndTests(LiveServer server) => _s = server;

    [Fact]
    public void Pairing_with_the_code_shown_on_the_server_works_and_a_wrong_code_is_refused()
    {
        var link = ServerClient.Pair("127.0.0.1", _s.Port, PairingCode.From(_s.Certificate.RawData));
        Assert.Equal(ServerLink.PinOf(_s.Certificate.RawData), link.Pin);

        var ex = Assert.Throws<ServerException>(() => ServerClient.Pair("127.0.0.1", _s.Port, "AAAA-BBBB-CCCC"));
        Assert.Contains("pairing code", ex.Message);
    }

    [Fact]
    public void A_server_with_another_certificate_is_not_trusted()
    {
        using var client = new ServerClient(new ServerLink("127.0.0.1", _s.Port, new string('0', 64), "FAKE"));
        Assert.Throws<ServerUnavailableException>(() => client.Hello());
    }

    [Fact]
    public void Payees_work_through_the_server_exactly_like_on_one_PC()
    {
        var (client, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        var payees = new PayeeService(LiveServer.Remote(client), "admin");

        payees.Add(new Payee { Name = "Remote Traders", Contact = "011 222 3333" });
        var found = Assert.Single(payees.Search("Remote Traders", false));
        Assert.Equal("011 222 3333", found.Contact);

        // The same "already exists" message as on one PC (the database error travels back)
        var ex = Assert.Throws<InvalidOperationException>(() => payees.Add(new Payee { Name = "remote traders" }));
        Assert.Contains("already exists", ex.Message);

        // And the main PC sees exactly what was saved
        Assert.Single(new PayeeService(_s.Local(), "admin").Search("Remote Traders", false));
    }

    [Fact]
    public void A_whole_cheque_can_be_made_from_a_connected_PC()
    {
        var (client, login, name) = _s.NewAccountant();
        var open = LiveServer.Remote(client);
        var cipher = FieldCipher.FromFieldKey(Convert.FromBase64String(login.FieldKey));

        var banks = new BankAccountService(open, name, cipher);
        var account = banks.AddAccount(new BankAccount { BankName = "Commercial Bank", AccountName = "Remote Ltd" }, "8001234567");
        var book = banks.AddBook(account, 501, 550);
        var payee = new PayeeService(open, name).Add(new Payee { Name = "Cheque Payee " + name });

        var cheques = new ChequeService(open, name);
        var id = cheques.CreateDraft(book, payee, 125050, new DateTime(2026, 11, 27));

        var row = Assert.Single(cheques.List(null, null), r => r.Id == id);
        Assert.Equal(125050, row.AmountCents);
        Assert.Equal("2026-11-27", row.ChequeDate);

        // The account number saved from the connected PC can be read on the main PC with the database key
        Assert.Equal("8001234567", new BankAccountService(_s.Local(), "admin", _s.Master).RevealNumber(account));

        // The activity log is whole, and the entries carry the accountant's name
        using var c = open();
        Assert.True(new AuditWriter(c).Verify().Ok);
        Assert.True(c.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE user_name = @name", new { name }) >= 3);
    }

    public static IEnumerable<object?[]> Values() => new List<object?[]>
    {
        new object?[] { "text with 'quotes' and ünïcode" },
        new object?[] { 42 },
        new object?[] { long.MaxValue },
        new object?[] { 1.5 },
        new object?[] { true },
        new object?[] { 12.50m },
        new object?[] { new DateTime(2026, 11, 27, 10, 30, 0) },
        new object?[] { new DateTime(2026, 11, 27, 10, 30, 15, 123) },
        new object?[] { new DateTimeOffset(2026, 11, 27, 10, 30, 0, TimeSpan.FromHours(5.5)) },
        new object?[] { new byte[] { 0, 1, 2, 255 } },
        new object?[] { null },
        new object?[] { DayOfWeek.Friday },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void Every_kind_of_value_is_stored_exactly_as_on_one_PC(object? value)
    {
        var (client, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        using var local = _s.Local()();
        using var remote = LiveServer.Remote(client)();

        var onMainPc = local.ExecuteScalar<object>("SELECT @v", new { v = value });
        var fromClient = remote.ExecuteScalar<object>("SELECT @v", new { v = value });

        Assert.Equal(onMainPc, fromClient);
        Assert.Equal(local.ExecuteScalar<string>("SELECT typeof(@v)", new { v = value }),
                     remote.ExecuteScalar<string>("SELECT typeof(@v)", new { v = value }));
    }

    [Fact]
    public void Empty_results_look_the_same_as_on_one_PC()
    {
        var (client, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        using var c = LiveServer.Remote(client)();
        using var cmd = c.CreateCommand();

        cmd.CommandText = "SELECT name FROM payee WHERE 1 = 0";
        Assert.Null(cmd.ExecuteScalar());              // no row
        cmd.CommandText = "SELECT NULL";
        Assert.Equal(DBNull.Value, cmd.ExecuteScalar()); // a row with an empty value
    }

    [Fact]
    public void An_unfinished_transaction_is_cancelled()
    {
        var (client, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        using var c = LiveServer.Remote(client)();
        var name = "Cancelled " + Guid.NewGuid().ToString("N")[..6];

        using (var tx = c.BeginTransaction())
        {
            c.Execute(@"INSERT INTO payee (name, is_active, created_at, updated_at) VALUES (@name, 1, 'x', 'x')", new { name }, tx);
            // no Commit
        }

        Assert.Equal(0L, c.ExecuteScalar<long>("SELECT COUNT(*) FROM payee WHERE name = @name", new { name }));
    }

    [Fact]
    public void The_server_refuses_unsafe_commands_and_false_names_from_a_PC()
    {
        var (client, _, _) = _s.NewAccountant();
        using var c = LiveServer.Remote(client)();

        Assert.ThrowsAny<SqliteException>(() => c.Execute("DROP TABLE payee"));
        Assert.ThrowsAny<SqliteException>(() => c.Execute("PRAGMA rekey = 'stolen'"));
        Assert.ThrowsAny<SqliteException>(() => new AuditWriter(c).Write("admin", "USER_REMOVED", "pretending to be the Admin"));
    }

    [Fact]
    public void A_signed_in_person_cannot_set_a_new_password_without_the_current_one()
    {
        var (client, _, _) = _s.NewAccountant();
        Assert.Equal(403, Assert.Throws<ServerException>(() => client.NewPassword("Taken-Over-Password-1")).Status);
    }

    [Fact]
    public void An_accountant_cannot_change_Admin_settings_through_the_server()
    {
        var (client, _, _) = _s.NewAccountant();
        using var c = LiveServer.Remote(client)();
        Assert.ThrowsAny<SqliteException>(() => c.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES ('large_amount_cents', '1')
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value"));
        Assert.ThrowsAny<SqliteException>(() => c.Execute(
            "INSERT INTO change_log (at, user_name, table_name, action) VALUES ('now', 'admin', 'payee', 'ADD')"));
    }

    [Fact]
    public void Nobody_can_change_their_own_name_but_the_Admin_can_change_an_accountants()
    {
        // The accountant first: signing in as Admin again from this same PC ends the earlier Admin sign-in
        var (client, _, name) = _s.NewAccountant();
        Assert.Equal(403, Assert.Throws<ServerException>(() => client.RenameUser(name, "Another Name")).Status);

        var (admin, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        Assert.Equal(403, Assert.Throws<ServerException>(() => admin.RenameUser("admin", "Someone Else")).Status);
        admin.RenameUser(name, "Named By Admin");
    }

    [Fact]
    public void The_same_person_cannot_be_signed_in_on_two_computers_at_once()
    {
        // The Admin is signed in on the main PC itself
        var onMainPc = new SignInPresence.Entry(SignInPresence.NewId(), "admin", "Admin", "MAIN-PC",
                                                SignInPresence.OnThisPc, DateTime.UtcNow);
        SignInPresence.Write(_s.Company, onMainPc);
        try
        {
            var ex = Assert.Throws<ServerException>(() => _s.SignIn("admin", LiveServer.AdminPassword));
            Assert.Equal(423, ex.Status);
            Assert.Contains("MAIN-PC", ex.Message);
        }
        finally { SignInPresence.Remove(_s.Company, onMainPc.Id); }

        // Signed out there: it works
        var (admin, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        Assert.Contains(SignInPresence.Active(_s.Company, "admin"), e => e.Where == SignInPresence.OverNetwork);
        admin.Logout();
        Assert.DoesNotContain(SignInPresence.Active(_s.Company, "admin"), e => e.Where == SignInPresence.OverNetwork);
    }

    [Fact]
    public void An_accountant_cannot_do_Admin_work()
    {
        var (client, _, _) = _s.NewAccountant();
        var ex = Assert.Throws<ServerException>(() => client.AllUsers());
        Assert.Equal(403, ex.Status);
    }

    [Fact]
    public void A_new_user_must_choose_a_password_before_using_the_data()
    {
        var name = "new" + Guid.NewGuid().ToString("N")[..8];
        var (admin, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        admin.AddUser(name, "New Person", "Temp-Pass-456");

        var (client, login) = _s.SignIn(name, "Temp-Pass-456");
        Assert.True(login.MustChange);
        Assert.Equal(403, Assert.Throws<ServerException>(() => client.DbOpen()).Status);
        Assert.Equal(400, Assert.Throws<ServerException>(() => client.NewPassword("short")).Status);

        client.NewPassword("Long-Enough-Password");
        client.DbClose(client.DbOpen());
    }

    [Fact]
    public void A_wrong_password_is_refused()
    {
        var client = _s.NewClient();
        var ex = Assert.Throws<ServerException>(() => client.Login(_s.Company.Id, "admin", "not-the-password"));
        Assert.Equal(401, ex.Status);
        Assert.Null(client.Ticket);
    }

    [Fact]
    public void After_the_Admin_resets_a_password_that_person_is_signed_out_everywhere()
    {
        var (client, _, name) = _s.NewAccountant();
        client.Ping();

        var (admin, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        admin.ResetPassword(name, "Reset-Pass-789");

        Assert.Throws<ServerSignedOutException>(() => client.Ping());
    }

    [Fact]
    public void Each_company_has_its_own_users_passwords_and_data()
    {
        var client = _s.NewClient();
        Assert.Throws<ServerSignedOutException>(() => client.Companies());
        client.Login(_s.Company.Id, "admin", LiveServer.AdminPassword);
        var companies = client.Companies();
        Assert.Contains(companies, c => c.Id == _s.Company.Id && c.Name == "Test Company");
        Assert.Contains(companies, c => c.Id == _s.Second.Id && c.Name == "Second Company");

        // The first company's Admin password does not open the second company
        Assert.Equal(401, Assert.Throws<ServerException>(() => client.Login(_s.Second.Id, "admin", LiveServer.AdminPassword)).Status);

        // Signed in to the second company: only its own data
        var second = _s.NewClient();
        second.Login(_s.Second.Id, "admin", LiveServer.SecondPassword);
        var name = "Only In Second " + Guid.NewGuid().ToString("N")[..6];
        new PayeeService(LiveServer.Remote(second), "admin").Add(new Payee { Name = name });

        Assert.Single(new PayeeService(LiveServer.Remote(second), "admin").Search(name, false));
        Assert.Empty(new PayeeService(_s.Local(), "admin").Search(name, false));      // not in the first company
    }

    [Fact]
    public void A_company_that_is_not_on_the_server_is_refused()
    {
        var ex = Assert.Throws<ServerException>(() => _s.NewClient().Login("no-such-company", "admin", LiveServer.AdminPassword));
        Assert.Equal(400, ex.Status);
    }

    [Fact]
    public void The_user_list_needs_sign_in_and_hides_secret_slots()
    {
        // Not signed in: the list is refused. It used to be open, which let anyone on the network read every
        // sign-in name and role; the sign-in screen now asks the person to type their name instead.
        Assert.Throws<ServerSignedOutException>(() => _s.NewClient().Users(_s.Company.Id));

        // Signed in: it shows the people, but never the recovery or vendor slots.
        var (admin, _) = _s.SignIn("admin", LiveServer.AdminPassword);
        var users = admin.Users(_s.Company.Id);
        Assert.Contains(users, u => u.Name == "admin" && u.Role == KeyVault.AdminRole);
        Assert.DoesNotContain(users, u => u.Name == "recovery");
    }
}
