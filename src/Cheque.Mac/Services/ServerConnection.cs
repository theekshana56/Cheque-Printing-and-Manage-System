using System.Data;
using System.Text.Json;
using Cheque.Data;
using Cheque.Data.Remote;
using Cheque.Security;

namespace Cheque.Mac;

// The link to the main PC's Cheque System Server, while a company file kept there is open (the same as Windows).
// It is found from the .nd file next to the company file. A company on this Mac needs none.
public static class ServerConnection
{
    private static Timer? _keepAlive;

    public static ServerClient? Client { get; private set; }

    // The open company is on the main PC: every command goes there
    public static bool IsOn => Client != null && MacPaths.CompanyOnServer;
    public static string ServerName => Client?.Link.Machine ?? "";

    // Connects to the server named in the .nd file: by the computer's name first, then by its addresses.
    // Only the server whose certificate matches the .nd file is accepted.
    public static void Connect(NdInfo nd)
    {
        Disconnect();
        Exception? last = null;
        var hosts = new[] { nd.Machine, nd.Machine + ".local" }.Concat(nd.Addresses ?? new())
            .Where(h => !string.IsNullOrWhiteSpace(h)).Distinct();
        foreach (var host in hosts)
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

        // Tells the server every minute that this Mac is still here, so a signed-in person is not signed out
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

    // Before signing in: this Mac and the main PC must run the same version (the same database changes)
    public static string? VersionProblem()
    {
        var hello = Client!.Hello();
        if (hello.Protocol != RemoteProtocol.Version)
            return $"The main PC ({hello.Machine}) runs a different version of the Cheque System. Please update both to the same version.";
        var cmp = string.CompareOrdinal(Migrator.LatestScript(), hello.Schema);
        if (cmp > 0)
        {
            // The main PC updates itself when asked (from version 1.3.12)
            try
            {
                if (!Client!.RequestUpdate()) throw new InvalidOperationException("Automatic updates are off.");
                return $"This Mac has a newer version of the Cheque System than the main PC ({hello.Machine}). " +
                       "The main PC is now updating itself. This takes about 5 to 10 minutes; then sign in again.";
            }
            catch { return $"This Mac has a newer version of the Cheque System than the main PC ({hello.Machine}). Please update the main PC first."; }
        }
        if (cmp < 0) return $"The main PC ({hello.Machine}) has a newer version of the Cheque System. Please update this Mac first.";
        return null;
    }

    public static IDbConnection Open()
    {
        var conn = new RemoteDbConnection(Client!);
        conn.Open();
        return conn;
    }
}

// The people who can sign in: in this company's key file on this Mac, or kept by the main PC's server
public static class Accounts
{
    private static ServerClient? Server => ServerConnection.IsOn ? ServerConnection.Client : null;

    private static UserAccount From(UserInfo u) => new(u.Name, u.DisplayName, u.Role, u.MustChange);

    private static byte[] Master() => Session.MasterKey ?? throw new InvalidOperationException("Please sign in again.");

    public static List<UserAccount> ListForSignIn()
        => Server == null ? KeyVault.ListUsers(MacPaths.KeyFile) : Server.Users(MacPaths.Company!.Id).Select(From).ToList();

    // With "must change password" (the Admin's Users page)
    public static List<UserAccount> ListAll()
        => Server == null ? KeyVault.ListUsers(MacPaths.KeyFile) : Server.AllUsers().Select(From).ToList();

    public static UserAccount? Find(string name) => ListForSignIn().FirstOrDefault(u => u.Name == name);

    public static UserAccount Add(string signInName, string displayName, string tempPassword)
        => Server == null
            ? KeyVault.AddAccountant(MacPaths.KeyFile, signInName, displayName, tempPassword, Master())
            : From(Server.AddUser(signInName, displayName, tempPassword));

    public static void ResetPassword(string name, string tempPassword)
    {
        if (Server == null) KeyVault.ResetPassword(MacPaths.KeyFile, name, tempPassword, Master());
        else Server.ResetPassword(name, tempPassword);
    }

    public static void Remove(string name)
    {
        if (Server == null) KeyVault.RemoveUser(MacPaths.KeyFile, name);
        else Server.RemoveUser(name);
    }

    public static void Rename(string name, string displayName)
    {
        if (Server == null) KeyVault.SetDisplayName(MacPaths.KeyFile, name, displayName);
        else Server.RenameUser(name, displayName);
    }

    // False when the current password is wrong
    public static bool ChangeOwnPassword(string current, string next)
    {
        if (Server == null) return KeyVault.ChangePassword(MacPaths.KeyFile, Session.UserName, current, next);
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
}

// The main PCs this Mac user has connected to, and the fingerprint each one had (like a browser remembering a site)
public static class KnownServers
{
    private record Entry(string Machine, string Pin, DateTime At);

    private static string ListFile => Path.Combine(MacPaths.DataDir, "known-servers.json");

    private static Dictionary<string, Entry> Load()
    {
        try
        {
            return File.Exists(ListFile) ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(ListFile)) ?? new() : new();
        }
        catch { return new(); }
    }

    // True if this company was opened here before with a different main PC fingerprint
    public static bool Changed(NdInfo nd)
        => Load().TryGetValue(nd.Company, out var known) && !string.Equals(known.Pin, nd.Pin, StringComparison.OrdinalIgnoreCase);

    public static void Remember(NdInfo nd)
    {
        try
        {
            var all = Load();
            all[nd.Company] = new Entry(nd.Machine, nd.Pin, DateTime.UtcNow);
            Directory.CreateDirectory(MacPaths.DataDir);
            File.WriteAllText(ListFile, JsonSerializer.Serialize(all));
        }
        catch { /* only a safety check */ }
    }
}
