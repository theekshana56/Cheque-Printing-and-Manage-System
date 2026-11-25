using System.Data;
using System.Security.Cryptography;
using System.Text;
using Dapper;

namespace Cheque.Data;

public class AuditRow
{
    public long Id { get; set; }
    public string At { get; set; } = "";
    public string? UserName { get; set; }
    public string? PcName { get; set; }
    public string Action { get; set; } = "";
    public string? Details { get; set; }
    public string PrevHash { get; set; } = "";
    public string Hash { get; set; } = "";
}

public class AuditWriter
{
    private const string GenesisHash = "GENESIS";   // "previous hash" of the very first entry
    private readonly IDbConnection _conn;

    public AuditWriter(IDbConnection conn) => _conn = conn;

    // Adds one entry to the log
    public void Write(string userName, string action, string? details = null, IDbTransaction? tx = null)
    {
        var ownsTransaction = tx == null;
        tx ??= _conn.BeginTransaction();
        try
        {
            var prev = _conn.ExecuteScalar<string?>(
                "SELECT hash FROM audit_log ORDER BY id DESC LIMIT 1", transaction: tx) ?? GenesisHash;

            var at = DateTime.UtcNow.ToString("o");
            var pc = Environment.MachineName;
            var hash = ComputeHash(prev, at, userName, pc, action, details);

            _conn.Execute(
                @"INSERT INTO audit_log (at, user_name, pc_name, action, details, prev_hash, hash)
              VALUES (@at, @userName, @pc, @action, @details, @prev, @hash)",
                new { at, userName, pc, action, details, prev, hash }, tx);

            if (ownsTransaction) tx.Commit();
        }
        catch
        {
            if (ownsTransaction) tx.Rollback();
            throw;
        }
        finally
        {
            if (ownsTransaction) tx.Dispose();
        }
    }

    // Checks the whole chain. Returns (true, null) or (false, id of the first broken row)
    public (bool Ok, long? BrokenAtId) Verify()
    {
        var rows = _conn.Query<AuditRow>(
            @"SELECT id, at, user_name AS UserName, pc_name AS PcName, action, details,
                     prev_hash AS PrevHash, hash
              FROM audit_log ORDER BY id").ToList();

        var prev = GenesisHash;
        foreach (var r in rows)
        {
            var expected = ComputeHash(prev, r.At, r.UserName, r.PcName, r.Action, r.Details);
            if (r.PrevHash != prev || r.Hash != expected)
                return (false, r.Id);
            prev = r.Hash;
        }
        return (true, null);
    }

    private static string ComputeHash(string prev, string at, string? user, string? pc,
                                      string action, string? details)
    {
        var text = string.Join("\u001F", prev, at, user ?? "", pc ?? "", action, details ?? "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}