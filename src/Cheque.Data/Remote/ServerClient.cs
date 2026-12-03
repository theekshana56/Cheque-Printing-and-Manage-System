using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Cheque.Data.Remote;

// The server cannot be reached (it is off, the network is down, or the address is wrong)
public class ServerUnavailableException : Exception
{
    public ServerUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

// The server said no (wrong password, not allowed, too many attempts ...). Status is the HTTP status.
public class ServerException : Exception
{
    public int Status { get; }
    public int SecondsLocked { get; }

    public ServerException(int status, string message, int secondsLocked = 0) : base(message)
    {
        Status = status;
        SecondsLocked = secondsLocked;
    }
}

// The sign-in on the server ended (the PC was quiet too long, the Admin reset the password, the server restarted)
public class ServerSignedOutException : ServerException
{
    public ServerSignedOutException(string message) : base(401, message) { }
}

// Where the shared server is, and the fingerprint of its certificate (saved after pairing).
// On a client PC this is kept in server-link.json: the program's ".ND file".
public record ServerLink(string Host, int Port, string Pin, string Machine)
{
    public static ServerLink? Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<ServerLink>(File.ReadAllText(file), RemoteProtocol.Json) : null; }
        catch { return null; }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, RemoteProtocol.Json));
    }

    public static string PinOf(byte[] certificate) => Convert.ToHexString(SHA256.HashData(certificate));
}

// Talks to the shared server. Only a server whose certificate matches the saved fingerprint is accepted.
public sealed class ServerClient : IDisposable
{
    private readonly HttpClient _http;

    public ServerLink Link { get; }
    public string? Ticket { get; private set; }

    public ServerClient(ServerLink link)
    {
        Link = link;
        _http = MakeHttp(link.Host, link.Port, cert => cert != null &&
            string.Equals(ServerLink.PinOf(cert.GetRawCertData()), link.Pin, StringComparison.OrdinalIgnoreCase));
    }

    // First connection to a server: the person typed the pairing code shown on the server.
    // Returns the link to save, or throws if the code does not match (a wrong or fake server).
    public static ServerLink Pair(string host, int port, string pairingCode)
    {
        string? pin = null;
        var certSeen = false;
        var codeMatched = false;
        using var http = MakeHttp(host, port, cert =>
        {
            if (cert == null) return false;
            certSeen = true;
            var raw = cert.GetRawCertData();
            codeMatched = PairingCode.Matches(pairingCode, raw);
            if (codeMatched) pin = ServerLink.PinOf(raw);
            return codeMatched;
        });

        HelloReply hello;
        try
        {
            using var response = http.Send(new HttpRequestMessage(HttpMethod.Get, "api/hello"));
            response.EnsureSuccessStatusCode();
            hello = Read<HelloReply>(response);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // The server answered but its certificate does not fit the code: a mistyped code, or not our server
            if (certSeen && !codeMatched)
                throw new ServerException(400, "The pairing code does not match this server. Check the code shown on the main PC.");
            throw new ServerUnavailableException(
                $"Could not reach the Cheque System Server at {host}:{port}. Check the address, that the main PC is on, " +
                "and that the server is started there.", ex);
        }

        if (hello.Protocol != RemoteProtocol.Version)
            throw new ServerException(400, "The server is a different version of the Cheque System. Please update both PCs to the same version.");
        return new ServerLink(host, port, pin!, hello.Machine);
    }

    // ---------- open to all ----------

    public HelloReply Hello() => Send<HelloReply>(HttpMethod.Get, "api/hello", null);

    public List<CompanyEntry> Companies() => Send<List<CompanyEntry>>(HttpMethod.Get, "api/companies", null);

    // The people of one company (each company has its own users and passwords)
    public List<UserInfo> Users(string company)
        => Send<List<UserInfo>>(HttpMethod.Get, "api/users?company=" + Uri.EscapeDataString(company), null);

    public LoginReply Login(string company, string user, string password)
    {
        var reply = Send<LoginReply>(HttpMethod.Post, "api/login", new LoginRequest(company, user, password), passwordCheck: true);
        Ticket = reply.Ticket;
        return reply;
    }

    // ---------- signed in ----------

    public void Logout()
    {
        if (Ticket == null) return;
        try { Send<object>(HttpMethod.Post, "api/logout", null); } catch { /* signing out locally is enough */ }
        Ticket = null;
    }

    public void Ping() => Send<object>(HttpMethod.Post, "api/ping", null);

    // Asks the main PC to update itself to the newest version (no sign-in needed).
    // False: the Admin turned automatic updates off, so the main PC must be updated by hand.
    public bool RequestUpdate() => Send<AutoUpdateReply>(HttpMethod.Post, "api/update-request", null)?.On == true;

    // Settings > Program updates (the Admin may change it)
    public bool AutoUpdateOn() => Send<AutoUpdateReply>(HttpMethod.Post, "api/auto-update", null).On;
    public void SetAutoUpdate(bool on) => Send<AutoUpdateReply>(HttpMethod.Post, "api/auto-update/set", new AutoUpdateReply(on));

    // A wrong password: ServerException with Status 422
    public void VerifyPassword(string password)
        => Send<object>(HttpMethod.Post, "api/password/verify", new PasswordRequest(password));

    public void NewPassword(string password) => Send<object>(HttpMethod.Post, "api/password/new", new PasswordRequest(password));

    // A wrong current password: ServerException with Status 422
    public void ChangePassword(string current, string newPassword)
        => Send<object>(HttpMethod.Post, "api/password/change", new ChangePasswordRequest(current, newPassword));

    public List<UserInfo> AllUsers() => Send<List<UserInfo>>(HttpMethod.Post, "api/users/list", null);

    public UserInfo AddUser(string signInName, string displayName, string tempPassword)
        => Send<UserInfo>(HttpMethod.Post, "api/users/add", new AddUserRequest(signInName, displayName, tempPassword));

    public void ResetPassword(string name, string tempPassword)
        => Send<object>(HttpMethod.Post, "api/users/reset", new UserRequest(name, tempPassword));

    public void RemoveUser(string name) => Send<object>(HttpMethod.Post, "api/users/remove", new UserRequest(name, null));

    public void RenameUser(string name, string displayName)
        => Send<object>(HttpMethod.Post, "api/users/rename", new UserRequest(name, displayName));

    public string NewRecoveryKey() => Send<RecoveryReply>(HttpMethod.Post, "api/recovery/new", null).RecoveryKey;

    // ---------- the database ----------

    public string DbOpen() => Send<OpenReply>(HttpMethod.Post, "api/db/open", null).Cid;
    public void DbClose(string cid) => Send<object>(HttpMethod.Post, "api/db/close", new CidRequest(cid));
    public void DbBegin(string cid, bool deferred) => Send<object>(HttpMethod.Post, "api/db/begin", new BeginRequest(cid, deferred));
    public void DbCommit(string cid) => Send<object>(HttpMethod.Post, "api/db/commit", new CidRequest(cid));
    public void DbRollback(string cid) => Send<object>(HttpMethod.Post, "api/db/rollback", new CidRequest(cid));
    public ExecReply DbExec(ExecRequest request) => Send<ExecReply>(HttpMethod.Post, "api/db/exec", request);

    public void Dispose() => _http.Dispose();

    // ---------- sending ----------

    // passwordCheck: for sign-in and password checks a 401 means "wrong password", not "signed out"
    private T Send<T>(HttpMethod method, string path, object? body, bool passwordCheck = false)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body != null)
            request.Content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), RemoteProtocol.Json),
                                                Encoding.UTF8, "application/json");
        if (Ticket != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Ticket);

        HttpResponseMessage response;
        try
        {
            // Sent synchronously on purpose: the program's database code is synchronous
            response = _http.Send(request);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new ServerUnavailableException(
                $"Lost the connection to the Cheque System Server ({Link.Machine}). Check that the main PC is on and the network is working.", ex);
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
                return typeof(T) == typeof(object) ? default! : Read<T>(response);

            ErrorReply? error = null;
            try { error = Read<ErrorReply>(response); } catch { /* not a message from our server */ }
            var message = error?.Message ?? $"The server answered {(int)response.StatusCode}.";

            if (response.StatusCode == HttpStatusCode.Conflict && error != null)
                throw new SqliteException(message, error.SqliteCode);     // the same error as on one PC
            if (response.StatusCode == HttpStatusCode.Unauthorized && !passwordCheck)
            {
                Ticket = null;
                throw new ServerSignedOutException(message);
            }
            throw new ServerException((int)response.StatusCode, message, error?.SecondsLocked ?? 0);
        }
    }

    private static T Read<T>(HttpResponseMessage response)
    {
        using var stream = response.Content.ReadAsStream();
        return JsonSerializer.Deserialize<T>(stream, RemoteProtocol.Json)
               ?? throw new InvalidDataException("The server sent an empty answer.");
    }

    private static HttpClient MakeHttp(string host, int port, Func<X509Certificate?, bool> trust)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
            SslOptions = new SslClientAuthenticationOptions
            {
                // Our server's certificate is not from a public authority: it is trusted by its fingerprint instead
                RemoteCertificateValidationCallback = (_, cert, _, _) => trust(cert)
            }
        };
        return new HttpClient(handler)
        {
            BaseAddress = new Uri($"https://{host}:{port}/"),
            Timeout = TimeSpan.FromSeconds(60),
            DefaultRequestHeaders = { { RemoteProtocol.PcHeader, Environment.MachineName } }
        };
    }
}
