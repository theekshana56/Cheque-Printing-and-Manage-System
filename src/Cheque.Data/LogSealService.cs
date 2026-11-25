using System.Data;
using Dapper;

namespace Cheque.Data;

public class LogSeal
{
    public long Entries { get; set; }
    public string LastHash { get; set; } = "";
    public bool Ok { get; set; }
    public long? BrokenAtId { get; set; }

    /// <summary>A short code to compare by eye, like 3F9A-12BC-77D0-AE45.</summary>
    public string Code => LastHash.Length < 16
        ? LastHash
        : string.Join("-", Enumerable.Range(0, 4).Select(i => LastHash.Substring(i * 4, 4)));
}

public class LogSealService
{
    private readonly Func<IDbConnection> _open;

    public LogSealService(Func<IDbConnection> open) => _open = open;

    public LogSeal Get()
    {
        using var conn = _open();
        var check = new AuditWriter(conn).Verify();
        return new LogSeal
        {
            Entries = conn.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log"),
            LastHash = conn.ExecuteScalar<string?>("SELECT hash FROM audit_log ORDER BY id DESC LIMIT 1") ?? "GENESIS",
            Ok = check.Ok,
            BrokenAtId = check.BrokenAtId
        };
    }

    /// <summary>Does the log, as it is today, still contain exactly this history up to that many entries?</summary>
    public bool Matches(long entries, string code)
    {
        var wanted = new string((code ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (wanted.Length != 16 || entries < 1) return false;

        using var conn = _open();
        var hash = conn.ExecuteScalar<string?>(
            "SELECT hash FROM audit_log ORDER BY id LIMIT 1 OFFSET @skip", new { skip = entries - 1 });
        return hash != null && hash.StartsWith(wanted, StringComparison.OrdinalIgnoreCase);
    }
}