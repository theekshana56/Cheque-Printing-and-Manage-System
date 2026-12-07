using Cheque.Data;
using Cheque.Data.Remote;
using Cheque.Security;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Cheque.Server;

// Everything a PC can ask the server. Each request (except hello, users and login) needs the ticket
// the PC got at sign-in, sent from the same PC address.
public sealed class Api
{
    private readonly ServerPaths _paths;
    private readonly Tickets _tickets;
    private readonly LoginLimiter _limiter;
    private readonly DbSessions _sessions;
    private readonly object _keyFileGate = new();     // one change to the users file at a time

    // Each password check takes about 64 MB of memory for a moment (that is what makes guessing slow).
    // At most two run at the same time, so many sign-in attempts sent at once cannot use up the server's memory.
    private readonly SemaphoreSlim _passwordChecks = new(2, 2);

    public Api(ServerPaths paths, Tickets tickets, LoginLimiter limiter, DbSessions sessions)
    {
        _paths = paths;
        _tickets = tickets;
        _limiter = limiter;
        _sessions = sessions;

        // Sign-ins from before the server (re)started are gone: they must not keep anyone out
        try
        {
            foreach (var c in _paths.Companies())
                try { SignInPresence.RemoveAll(c, SignInPresence.OverNetwork); } catch { }
        }
        catch { /* no companies yet */ }
    }

    // The server program's version, so a PC can say which versions differ
    internal static readonly string ServerVersion = typeof(Api).Assembly.GetName().Version is { } v
        ? $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}" : "";

    public void Map(WebApplication app)
    {
        // ---------- open to every PC on the network ----------
        app.MapGet("/api/hello", () =>
            Results.Json(new HelloReply("Cheque System Server", RemoteProtocol.Version, Migrator.LatestScript(), Environment.MachineName,
                                        ServerVersion)));

        // Signed-in only. A PC opens a company from the .nd file next to the company file (like QuickBooks), so
        // nothing needs this before signing in; leaving it open let anyone on the network read the company names.
        app.MapGet("/api/companies", (HttpContext ctx) => Signed(ctx, _ =>
            Results.Json(_paths.Companies().Select(c => new CompanyEntry(c.Id, c.Name)).ToList())));

        // The sign-in screen's list of people of one company (names only, as the sign-in screen on one PC shows them)
        // Signed-in only: this used to be open so the sign-in screen could list users, but that let anyone on the
        // network read every sign-in name and role. The sign-in screen now asks the person to type their name, so
        // only an already-signed-in PC (for example the one sending email) needs this.
        app.MapGet("/api/users", (HttpContext ctx) => Signed(ctx, t =>
            Results.Json(KeyVault.ListUsers(t.Company.KeyFile)
                .Select(u => new UserInfo(u.Name, u.DisplayName, u.Role, false)).ToList())));

        app.MapPost("/api/login", (HttpContext ctx, LoginRequest r) => Safe(() => OnePasswordCheck(() => Login(ctx, r))));

        // A PC that already runs a newer version asks the main PC to update itself (within about 5 minutes).
        // Anyone may ask: only a newer version signed by C-Range is ever installed.
        app.MapPost("/api/update-request", () => Safe(() =>
            Results.Json(new AutoUpdateReply(AutoUpdate.Request(_paths)))));

        // ---------- signed in ----------
        app.MapPost("/api/logout", (HttpContext ctx) => Signed(ctx, t =>
        {
            _sessions.CloseAllFor(t.Id);
            _tickets.End(t.Id);
            ServerLog.Write($"Signed out: {t.User} on {t.Pc}");
            return Results.Ok();
        }, allowMustChange: true));

        app.MapPost("/api/ping", (HttpContext ctx) => Signed(ctx, _ => Results.Ok(), allowMustChange: true));

        // The lock screen: is this still the right person?
        app.MapPost("/api/password/verify", (HttpContext ctx, PasswordRequest r) => Signed(ctx, t => OnePasswordCheck(() =>
        {
            var locked = _limiter.SecondsLocked(LimitKey(t.Company.Id, t.User), t.Ip);
            if (locked > 0) return Fail(429, $"Too many wrong attempts. Try again in {locked} s.", locked);

            var master = KeyVault.UnlockWithPassword(t.Company.KeyFile, t.User, r.Password ?? "");
            if (master == null)
            {
                _limiter.RecordFailure(LimitKey(t.Company.Id, t.User), t.Ip);
                return Fail(422, "Wrong password.");      // 422, not 401: the person is still signed in
            }
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(master);
            return Results.Ok();
        })));

        // First sign-in with a temporary password: the person chooses their own
        app.MapPost("/api/password/new", (HttpContext ctx, PasswordRequest r) => Signed(ctx, t =>
        {
            // Only right after a temporary password. Any other time the current password is needed (Change my password),
            // so nobody can take over a PC that was left signed in.
            if (!t.MustChange) return Fail(403, "Please use \"Change my password\" and type your current password.");
            CheckNewPassword(r.Password);
            lock (_keyFileGate) KeyVault.SetPassword(t.Company.KeyFile, t.User, r.Password, t.Master);
            t.MustChange = false;
            return Results.Ok();
        }, allowMustChange: true));

        app.MapPost("/api/password/change", (HttpContext ctx, ChangePasswordRequest r) => Signed(ctx, t => OnePasswordCheck(() =>
        {
            var locked = _limiter.SecondsLocked(LimitKey(t.Company.Id, t.User), t.Ip);
            if (locked > 0) return Fail(429, $"Too many wrong attempts. Try again in {locked} s.", locked);
            CheckNewPassword(r.New);

            bool ok;
            lock (_keyFileGate) ok = KeyVault.ChangePassword(t.Company.KeyFile, t.User, r.Current ?? "", r.New);
            if (!ok)
            {
                _limiter.RecordFailure(LimitKey(t.Company.Id, t.User), t.Ip);
                return Fail(422, "Your current password is not right.");
            }
            return Results.Ok();
        })));

        // ---------- the main PC's automatic update (Settings > Program updates) ----------
        app.MapPost("/api/auto-update", (HttpContext ctx) => Signed(ctx, _ =>
            Results.Json(new AutoUpdateReply(AutoUpdateSetting.IsOn(_paths.DataDir)))));

        app.MapPost("/api/auto-update/set", (HttpContext ctx, AutoUpdateReply r) => Signed(ctx, t =>
        {
            AutoUpdateSetting.Set(_paths.DataDir, r.On, t.User);
            ServerLog.Write($"Automatic updates turned {(r.On ? "on" : "off")} by {t.User} on {t.Pc}");
            return Results.Json(new AutoUpdateReply(r.On));
        }, adminOnly: true));

        // ---------- users (Admin) ----------
        app.MapPost("/api/users/list", (HttpContext ctx) => Signed(ctx, t =>
            Results.Json(KeyVault.ListUsers(t.Company.KeyFile)
                .Select(u => new UserInfo(u.Name, u.DisplayName, u.Role, u.MustChange)).ToList()), adminOnly: true));

        app.MapPost("/api/users/add", (HttpContext ctx, AddUserRequest r) => Signed(ctx, t =>
        {
            if (string.IsNullOrEmpty(r.TempPassword)) throw new ArgumentException("Please enter a temporary password.");
            UserAccount u;
            lock (_keyFileGate) u = KeyVault.AddAccountant(t.Company.KeyFile, r.SignInName, r.DisplayName, r.TempPassword, t.Master);
            return Results.Json(new UserInfo(u.Name, u.DisplayName, u.Role, u.MustChange));
        }, adminOnly: true));

        app.MapPost("/api/users/reset", (HttpContext ctx, UserRequest r) => Signed(ctx, t =>
        {
            if (string.IsNullOrEmpty(r.Value)) throw new ArgumentException("Please enter a temporary password.");
            lock (_keyFileGate) KeyVault.ResetPassword(t.Company.KeyFile, r.Name, r.Value, t.Master);
            SignOutEverywhere(t.Company.Id, r.Name);
            return Results.Ok();
        }, adminOnly: true));

        app.MapPost("/api/users/remove", (HttpContext ctx, UserRequest r) => Signed(ctx, t =>
        {
            lock (_keyFileGate) KeyVault.RemoveUser(t.Company.KeyFile, r.Name);
            SignOutEverywhere(t.Company.Id, r.Name);
            return Results.Ok();
        }, adminOnly: true));

        // Only the Admin can change a name, and only someone else's: nobody changes their own name (the Admin included),
        // so the records always show the same name
        app.MapPost("/api/users/rename", (HttpContext ctx, UserRequest r) => Signed(ctx, t =>
        {
            if (!t.IsAdmin) return Fail(403, "Only the Admin can change a person's name.");
            if (r.Name == t.User) return Fail(403, "Your own name cannot be changed.");
            lock (_keyFileGate) KeyVault.SetDisplayName(t.Company.KeyFile, r.Name, r.Value ?? "");
            foreach (var other in _tickets.ForUser(t.Company.Id, r.Name)) other.DisplayName = (r.Value ?? "").Trim();
            return Results.Ok();
        }));

        app.MapPost("/api/recovery/new", (HttpContext ctx) => Signed(ctx, t =>
        {
            string text;
            lock (_keyFileGate) text = KeyVault.RegenerateRecoveryKey(t.Company.KeyFile, t.Master);
            return Results.Json(new RecoveryReply(text));
        }, adminOnly: true));

        // ---------- the database ----------
        app.MapPost("/api/db/open", (HttpContext ctx) => Signed(ctx, t => Results.Json(new OpenReply(_sessions.Open(t)))));

        app.MapPost("/api/db/close", (HttpContext ctx, CidRequest r) => Signed(ctx, t =>
        {
            _sessions.Close(r.Cid, t);
            return Results.Ok();
        }));

        app.MapPost("/api/db/begin", (HttpContext ctx, BeginRequest r) => Signed(ctx, t =>
        {
            SqlRelay.Begin(_sessions.Get(r.Cid, t), r.Deferred);
            return Results.Ok();
        }));

        app.MapPost("/api/db/commit", (HttpContext ctx, CidRequest r) => Signed(ctx, t =>
        {
            SqlRelay.Commit(_sessions.Get(r.Cid, t));
            return Results.Ok();
        }));

        app.MapPost("/api/db/rollback", (HttpContext ctx, CidRequest r) => Signed(ctx, t =>
        {
            SqlRelay.Rollback(_sessions.Get(r.Cid, t));
            return Results.Ok();
        }));

        app.MapPost("/api/db/exec", (HttpContext ctx, ExecRequest r) => Signed(ctx, t =>
            Results.Json(SqlRelay.Execute(_sessions.Get(r.Cid, t), r))));
    }

    // ---------- sign-in ----------

    private IResult Login(HttpContext ctx, LoginRequest r)
    {
        var ip = Ip(ctx);
        var user = (r.User ?? "").Trim();
        if (user.Length == 0 || user.Length > 64) return Fail(400, "Choose who you are.");
        var company = _paths.Company(r.Company);
        if (company == null) return Fail(400, "That company is not on the server. Choose the company again.");

        var key = LimitKey(company.Id, user);
        var locked = _limiter.SecondsLocked(key, ip);
        if (locked > 0) return Fail(429, $"Too many wrong attempts. You can try again in {locked} s.", locked);

        var master = KeyVault.UnlockWithPassword(company.KeyFile, user, r.Password ?? "");
        if (master == null)
        {
            _limiter.RecordFailure(key, ip);
            ServerLog.Write($"Wrong password for {user} ({company.Name}) from {Pc(ctx)} ({ip})");
            return Fail(401, "Wrong password.");
        }

        var account = KeyVault.FindUser(company.KeyFile, user);
        if (account == null)
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(master);
            return Fail(401, "Wrong password.");
        }

        // The same person must not be signed in on two computers at once (checked only after the right password,
        // so nobody can find out who is signed in without it)
        var pc = Pc(ctx);
        if (AlreadySignedIn(company, user, pc, ip) is { } other)
        {
            try
            {
                using var conn = new DbConnectionFactory(company.DbFile).Open(Convert.ToHexString(master));
                new AuditWriter(conn).Write(user, "LOGIN_REFUSED", $"from {pc} ({ip}): already signed in on {other.Pc}");
            }
            catch { /* the refusal stands even if it could not be written down */ }
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(master);
            ServerLog.Write($"Sign-in refused: {user} on {pc} ({ip}), already signed in on {other.Pc}");
            return Fail(423, other.Text);
        }

        lock (_keyFileGate) KeyVault.SecureSlot(company.KeyFile, user, r.Password!, master);

        // Bring the database up to date, then write the earlier wrong attempts and this sign-in into the log
        var keyHex = Convert.ToHexString(master);
        using (var conn = new DbConnectionFactory(company.DbFile).Open(keyHex))
        {
            Migrator.Run(conn);
            var audit = new AuditWriter(conn);
            foreach (var f in _limiter.TakeFailures(key))
                audit.Write(user, "LOGIN_FAILED", "Wrong password at " + f.At + " (UTC)");
            audit.Write(user, "LOGIN", $"from {Pc(ctx)} ({ip})");

        }

        var ticket = _tickets.Issue(company, user, account.Role, account.DisplayName, master, ip, Pc(ctx), account.MustChange);
        ServerLog.Write($"Signed in: {user} on {ticket.Pc} ({ip})");
        return Results.Json(new LoginReply(ticket.Id, user, account.Role, account.DisplayName, account.MustChange,
                                           Convert.ToBase64String(FieldCrypto.FieldKeyFor(master))));
    }

    // Runs one password check at a time slot (see _passwordChecks). The "too many attempts" check happens inside,
    // so attempts that were waiting see the wrong attempts recorded just before them.
    private IResult OnePasswordCheck(Func<IResult> work)
    {
        if (!_passwordChecks.Wait(TimeSpan.FromSeconds(20)))
            return Fail(503, "The main PC is busy. Please try again in a moment.");
        try { return work(); }
        finally { _passwordChecks.Release(); }
    }

    // Is this person signed in on another computer? (another PC through this server, or the main PC itself)
    private (string Pc, string Text)? AlreadySignedIn(CompanyInfo company, string user, string pc, string ip)
    {
        foreach (var old in _tickets.ForUser(company.Id, user))
        {
            // The same PC signing in again (the program was closed or restarted there), or a PC not heard from for
            // 3 minutes (switched off, connection lost): that old sign-in ends
            if ((old.Pc == pc && old.Ip == ip) || DateTime.UtcNow - old.LastSeenUtc > SignInPresence.Fresh)
            {
                _sessions.CloseAllFor(old.Id);
                _tickets.End(old.Id);
                continue;
            }
            return (old.Pc, SignInPresence.AlreadyText(old.DisplayName, old.Pc, old.StartedUtc));
        }

        try
        {
            foreach (var e in SignInPresence.Active(company, user))
                if (e.Where == SignInPresence.OnThisPc) return (e.Pc, SignInPresence.AlreadyText(e));
        }
        catch { /* the folder could not be read */ }
        return null;
    }

    // Wrong attempts are counted per person per company
    private static string LimitKey(string companyId, string user) => companyId + "/" + user;

    private void SignOutEverywhere(string companyId, string user)
    {
        foreach (var t in _tickets.ForUser(companyId, user))
        {
            _sessions.CloseAllFor(t.Id);
            _tickets.End(t.Id);
        }
    }

    private static void CheckNewPassword(string? password)
    {
        if (password == null || password.Length < 10)
            throw new ArgumentException("The password must be at least 10 characters.");
    }

    // ---------- helpers ----------

    private IResult Signed(HttpContext ctx, Func<Ticket, IResult> work, bool adminOnly = false, bool allowMustChange = false)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var ticket = header.StartsWith("Bearer ", StringComparison.Ordinal)
            ? _tickets.Find(header.Substring(7).Trim(), Ip(ctx))
            : null;

        if (ticket == null) return Fail(401, "Please sign in again.");
        if (ticket.MustChange && !allowMustChange) return Fail(403, "Please choose a new password first.");
        if (adminOnly && !ticket.IsAdmin) return Fail(403, "Only the Admin can do this.");

        return Safe(() => work(ticket));
    }

    private static IResult Safe(Func<IResult> work)
    {
        try
        {
            return work();
        }
        catch (SqliteException ex)
        {
            // The PC raises the same database error it would get on a single PC (e.g. 19 = a duplicate name)
            return Results.Json(new ErrorReply(ex.Message, ex.SqliteErrorCode), statusCode: 409);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            return Fail(400, ex.Message);
        }
        catch (Exception ex)
        {
            // The details stay in the server log on the main PC; the PC only gets a plain message
            ServerLog.Write("Error: " + ex);
            return Fail(500, "The main PC could not do this. The details are in its server log.");
        }
    }

    private static IResult Fail(int status, string message, int secondsLocked = 0)
        => Results.Json(new ErrorReply(message, 0, secondsLocked), statusCode: status);

    private static string Ip(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip == null) return "";
        return (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
    }

    private static string Pc(HttpContext ctx)
    {
        var name = ctx.Request.Headers[RemoteProtocol.PcHeader].ToString().Trim();
        return name.Length is > 0 and <= 64 && name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.')
            ? name : "unknown PC";
    }
}
