using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cheque.Data.Remote;

// What the shared server and the PCs send each other. Both sides use these same types.
public static class RemoteProtocol
{
    public const int Version = 1;
    public const int DefaultPort = 48620;
    public const string PcHeader = "X-Cheque-PC";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

// Version: the server program's version (empty from servers older than 1.3.10)
public record HelloReply(string Product, int Protocol, string Schema, string Machine, string? Version = null);

public record UserInfo(string Name, string DisplayName, string Role, bool MustChange);

// A company shared by the server (Id: its folder, Name: what people see)
public record CompanyEntry(string Id, string Name);

public record LoginRequest(string Company, string User, string Password);
public record LoginReply(string Ticket, string User, string Role, string DisplayName, bool MustChange, string FieldKey);

public record PasswordRequest(string Password);
public record ChangePasswordRequest(string Current, string New);

public record AddUserRequest(string SignInName, string DisplayName, string TempPassword);
public record UserRequest(string Name, string? Value);      // reset: Value = temporary password; rename: Value = new name
public record RecoveryReply(string RecoveryKey);

// The main PC's automatic update: on or off (also the answer to "please update")
public record AutoUpdateReply(bool On);

public record OpenReply(string Cid);
public record CidRequest(string Cid);
public record BeginRequest(string Cid, bool Deferred);

public record SqlParam(string Name, JsonNode? Value);
// Mode: "nonquery", "scalar" or "reader" (exactly like the three ways a command can be run)
public record ExecRequest(string Cid, string Sql, List<SqlParam> Params, string Mode);

public record ResultSet(List<string> Columns, List<string?> Types, List<List<JsonNode?>> Rows);
// NoRow: a "scalar" command found no row at all (different from a row whose value is empty)
public record ExecReply(int Affected, JsonNode? Scalar, List<ResultSet>? Sets, bool NoRow = false);

// SqliteCode: SQLite's error number, so the PC can raise the same error it would get on a single PC
public record ErrorReply(string Message, int SqliteCode = 0, int SecondsLocked = 0);

// A SQLite value on the wire. SQLite has only five kinds of value:
//   NULL -> null   INTEGER -> 123   REAL -> {"r":1.5}   TEXT -> "abc"   BLOB -> {"b":"base64"}
public static class RemoteValue
{
    public static JsonNode? ToJson(object? value) => value switch
    {
        null or DBNull => null,
        long l => JsonValue.Create(l),
        double d => new JsonObject { ["r"] = d },
        string s => JsonValue.Create(s),
        byte[] b => new JsonObject { ["b"] = Convert.ToBase64String(b) },
        _ => throw new ArgumentException("Not a SQLite value: " + value.GetType().Name)
    };

    // Returns long, double, string, byte[] or null
    public static object? FromJson(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject o when o.TryGetPropertyValue("r", out var r) && r != null:
                return r.GetValue<double>();
            case JsonObject o when o.TryGetPropertyValue("b", out var b) && b != null:
                return Convert.FromBase64String(b.GetValue<string>());
            case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                return v.GetValue<string>();
            case JsonValue v when v.GetValueKind() == JsonValueKind.Number:
                return v.GetValue<long>();
            default:
                throw new FormatException("Unknown value from the server.");
        }
    }
}

// The code shown on the server and typed once on each PC. It is taken from the server's certificate,
// so a PC can tell the real server from a fake one. 12 letters/digits = 60 bits.
public static class PairingCode
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTVWXYZ0123456789";     // no I, L, O, U: easy to read and type

    public static string From(byte[] certificate)
    {
        var hash = SHA256.HashData(certificate);
        ulong bits = 0;
        for (var i = 0; i < 8; i++) bits = (bits << 8) | hash[i];

        var chars = new char[12];
        for (var i = 0; i < 12; i++)
        {
            chars[i] = Alphabet[(int)(bits >> 59)];   // 5 bits at a time
            bits <<= 5;
        }
        var text = new string(chars);
        return $"{text[..4]}-{text[4..8]}-{text[8..]}";
    }

    public static bool Matches(string typed, byte[] certificate)
        => Normalize(typed) == Normalize(From(certificate));

    public static string Normalize(string? code)
        => new string((code ?? "").ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray())
            .Replace('O', '0').Replace('I', '1').Replace('L', '1');
}
