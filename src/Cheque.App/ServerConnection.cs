using System;
using System.Data;
using System.Linq;
using System.Threading;
using Cheque.Data;
using Cheque.Data.Remote;
using Cheque.Security;

namespace Cheque.App;

// The link to the main PC's Cheque System Server, while a company file kept there is open.
// It is found from the .nd file next to the company file (like QuickBooks). A company on this PC needs none.
public static class ServerConnection
{
    private static Timer? _keepAlive;

    public static ServerClient? Client { get; private set; }

    // This PC knows a company server (it may also have companies of its own)
    public static bool HasServer => Client != null;

    // The open company is on the server: every command goes there
    public static bool IsOn => Client != null && AppPaths.CompanyOnServer;
    public static string ServerName => Client?.Link.Machine ?? "";

    // Connects to the server named in a company's .nd file: by the PC's name first, then by its addresses.
    // Only the server whose certificate matches the .nd file is accepted.
    public static void Connect(NdInfo nd)
    {
        Disconnect();
        Exception? last = null;
        foreach (var host in new[] { nd.Machine }.Concat(nd.Addresses ?? new()).Where(h => !string.IsNullOrWhiteSpace(h)).Distinct())
        {
            var client = new ServerClient(new ServerLink(host, nd.Port, nd.Pin, nd.Machine));
            try
            {
                client.Hello();
                Client = client;
                break;
            }
            catch (Exception ex)
            {
                last = ex;
                client.Dispose();
            }
        }
        if (Client == null)
            throw new ServerUnavailableException(
                $"Could not reach the main PC ({nd.Machine}). Check that it is switched on, on the same network, " +
                "and that the company is still shared there.", last);

        // Tells the server every minute that this PC is still here, so a signed-in person is not signed out
        _keepAlive = new Timer(_ =>
        {
            var c = Client;
            if (c?.Ticket == null) return;
            try { c.Ping(); } catch { /* the next real request shows the problem */ }
        }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public static void Disconnect()
    {
        _keepAlive?.Dispose();
        _keepAlive = null;
        try { Client?.Logout(); } catch { }
        Client?.Dispose();
        Client = null;
    }

    // Before signing in: this PC and the server must run the same version (the same database changes).
    // PcOutdated: the main PC is newer. The person may still sign in, but only to update this PC.
    public static (string? Problem, bool PcOutdated) VersionProblem()
    {
        var hello = Client!.Hello();
        if (hello.Protocol != RemoteProtocol.Version)
            return ($"The main PC ({hello.Machine}) runs a different version of the Cheque System. Please update both PCs to the same version.", false);

        var mine = Migrator.LatestScript();
        var cmp = string.CompareOrdinal(mine, hello.Schema);
        // Which versions differ, e.g. "This PC: 1.3.9 (database 0023). Main PC: 1.3.7 (database 0022)."
        static string Db(string script) => script.Length >= 4 ? script[..4] : script;
        var versions = $" This PC: {UpdateService.CurrentVersion} (database {Db(mine)}). Main PC: " +
                       (string.IsNullOrEmpty(hello.Version) ? "an older version" : hello.Version) + $" (database {Db(hello.Schema)}).";
        if (cmp > 0)
        {
            // The main PC updates itself when asked (from version 1.3.12): no need to go to it
            var asked = false;
            try { asked = Client!.RequestUpdate(); } catch { /* an older main PC does not know this yet */ }
            return asked
                ? ($"This PC has a newer version of the Cheque System than the main PC ({hello.Machine})." + versions +
                   " The main PC is now updating itself to the newest version. This takes about 5 to 10 minutes; " +
                   "then sign in again. (The main PC must be switched on and connected to the internet.)", false)
                : ($"This PC has a newer version of the Cheque System than the main PC ({hello.Machine})." + versions +
                   " Update the main PC to the same version. If it was already updated, restart the main PC so its server " +
                   "runs the new version.", false);
        }
        if (cmp < 0)
            return ($"The main PC ({hello.Machine}) has a newer version of the Cheque System. Please update this PC first." + versions, true);
        return (null, false);
    }

    public static IDbConnection Open()
    {
        var conn = new RemoteDbConnection(Client!);
        conn.Open();
        return conn;
    }
}

// The people who can sign in. On one PC they are kept in this PC's key file; on a connected PC the server keeps them.
public static class Accounts
{
    private static ServerClient? Server => ServerConnection.IsOn ? ServerConnection.Client : null;

    private static UserAccount From(UserInfo u) => new(u.Name, u.DisplayName, u.Role, u.MustChange);

    private static byte[] Master() => Session.MasterKey ?? throw new InvalidOperationException("Please sign in again.");

    // Names and roles only (the sign-in screen, e-mail reminders)
    public static List<UserAccount> ListForSignIn()
        => Server == null ? KeyVault.ListUsers(AppPaths.KeyFile) : Server.Users(AppPaths.Company!.Id).Select(From).ToList();

    // With "must change password" (the Admin's Users page)
    public static List<UserAccount> ListAll()
        => Server == null ? KeyVault.ListUsers(AppPaths.KeyFile) : Server.AllUsers().Select(From).ToList();

    public static UserAccount? Find(string name) => ListForSignIn().FirstOrDefault(u => u.Name == name);

    public static UserAccount Add(string signInName, string displayName, string tempPassword)
        => Server == null
            ? KeyVault.AddAccountant(AppPaths.KeyFile, signInName, displayName, tempPassword, Master())
            : From(Server.AddUser(signInName, displayName, tempPassword));

    public static void ResetPassword(string name, string tempPassword)
    {
        if (Server == null) KeyVault.ResetPassword(AppPaths.KeyFile, name, tempPassword, Master());
        else Server.ResetPassword(name, tempPassword);
    }

    public static void Remove(string name)
    {
        if (Server == null) KeyVault.RemoveUser(AppPaths.KeyFile, name);
        else Server.RemoveUser(name);
    }

    public static void Rename(string name, string displayName)
    {
        if (Server == null) KeyVault.SetDisplayName(AppPaths.KeyFile, name, displayName);
        else Server.RenameUser(name, displayName);
    }

    // False when the current password is wrong
    public static bool ChangeOwnPassword(string current, string next)
    {
        if (Server == null) return KeyVault.ChangePassword(AppPaths.KeyFile, Session.UserName, current, next);
        try
        {
            Server.ChangePassword(current, next);
            return true;
        }
        catch (ServerException ex) when (ex.Status == 422)
        {
            return false;
        }
    }

    // The lock screen on a connected PC. False when the password is wrong; too many attempts throw with the wait.
    public static bool CheckOwnPasswordOnServer(string password)
    {
        try
        {
            Server!.VerifyPassword(password);
            return true;
        }
        catch (ServerException ex) when (ex.Status == 422)
        {
            return false;
        }
    }
}

// One line in the activity log under the person signed in (on this PC's data or on the server)
public static class AppAudit
{
    public static void Write(string action, string? details = null)
    {
        using var conn = AppDb.Open();
        new AuditWriter(conn).Write(Session.UserName, action, details);
    }
}
