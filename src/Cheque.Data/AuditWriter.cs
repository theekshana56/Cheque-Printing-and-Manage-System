using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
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

            // A security alert email for risky actions, when the Admin turned them on (never stops the log entry)
            try { EmailService.OnAudit(_conn, tx, userName, action, details); }
            catch { /* email is extra */ }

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
        var (ok, brokenAt, last) = Walk(0, GenesisHash);
        if (ok) Remember(last);
        else Forget();
        return (ok, brokenAt);
    }

    // ===== Quick check (Home page) =====
    // A full check reads every entry, which gets slower as the log grows over the years. The quick check
    // remembers the last entry that a full check found good, makes sure that entry is still exactly the same,
    // and then checks only the entries added after it. A full check is still done the first time after the
    // program opens and at least every few hours, so an older entry that was changed is still found.
    // The Activity log page, reports and the log seal always do the full check.

    public static readonly TimeSpan FullCheckEvery = TimeSpan.FromHours(4);

    private sealed record Checkpoint(long Id, string Hash, DateTime FullCheckAt);
    private static readonly ConcurrentDictionary<string, Checkpoint> Checkpoints = new();

    public (bool Ok, long? BrokenAtId) VerifyQuick()
    {
        if (!Checkpoints.TryGetValue(Key, out var cp) || DateTime.UtcNow - cp.FullCheckAt > FullCheckEvery)
            return Verify();

        // The last good entry must still be there and unchanged (a restored backup or a changed entry fails here)
        if (cp.Id > 0)
        {
            var row = _conn.QuerySingleOrDefault<AuditRow>(
                @"SELECT id, at, user_name AS UserName, pc_name AS PcName, action, details,
                         prev_hash AS PrevHash, hash
                  FROM audit_log WHERE id = @Id", new { cp.Id });
            if (row == null || row.Hash != cp.Hash ||
                ComputeHash(row.PrevHash, row.At, row.UserName, row.PcName, row.Action, row.Details) != cp.Hash)
                return Verify();
        }

        var (ok, brokenAt, last) = Walk(cp.Id, cp.Hash);
        if (!ok) return Verify();               // let the full check say exactly where it breaks
        if (last != null) Checkpoints[Key] = cp with { Id = last.Value.Id, Hash = last.Value.Hash };
        return (true, null);
    }

    // For tests: forget what was checked, so the next quick check is a full one
    public static void ForgetChecks() => Checkpoints.Clear();

    private string Key => (_conn as DbConnection)?.DataSource ?? _conn.ConnectionString;

    private void Remember((long Id, string Hash)? last)
        => Checkpoints[Key] = new Checkpoint(last?.Id ?? 0, last?.Hash ?? GenesisHash, DateTime.UtcNow);

    private void Forget() => Checkpoints.TryRemove(Key, out _);

    // Checks the entries after 'afterId', starting from that entry's hash. Reads one row at a time.
    private (bool Ok, long? BrokenAtId, (long Id, string Hash)? Last) Walk(long afterId, string startHash)
    {
        var rows = _conn.Query<AuditRow>(
            @"SELECT id, at, user_name AS UserName, pc_name AS PcName, action, details,
                     prev_hash AS PrevHash, hash
              FROM audit_log WHERE id > @afterId ORDER BY id", new { afterId }, buffered: false);

        var prev = startHash;
        (long Id, string Hash)? last = null;
        foreach (var r in rows)
        {
            var expected = ComputeHash(prev, r.At, r.UserName, r.PcName, r.Action, r.Details);
            if (r.PrevHash != prev || r.Hash != expected)
                return (false, r.Id, last);
            prev = r.Hash;
            last = (r.Id, r.Hash);
        }
        if (afterId > 0 && last == null) last = (afterId, startHash);
        return (true, null, last);
    }

    private static string ComputeHash(string prev, string at, string? user, string? pc,
                                      string action, string? details)
    {
        var text = string.Join("\u001F", prev, at, user ?? "", pc ?? "", action, details ?? "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}