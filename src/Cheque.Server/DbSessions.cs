using System.Collections.Concurrent;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Cheque.Data.Remote;
using Microsoft.Data.Sqlite;

namespace Cheque.Server;

// One open database connection that a PC is using (like one "using var conn = Open()" in the program).
public sealed class DbSession : IDisposable
{
    public string Cid { get; }
    public string TicketId { get; }
    public SqliteConnection Conn { get; }
    public SqliteTransaction? Tx { get; set; }
    public DateTime LastUsedUtc { get; set; } = DateTime.UtcNow;

    public DbSession(string cid, string ticketId, SqliteConnection conn)
    {
        Cid = cid;
        TicketId = ticketId;
        Conn = conn;
    }

    public void Dispose()
    {
        try { Tx?.Rollback(); } catch { /* already finished */ }
        Tx?.Dispose();
        Conn.Dispose();
    }
}

public sealed class DbSessions
{
    private readonly ConcurrentDictionary<string, DbSession> _all = new();
    private readonly ServerPaths _paths;

    public const int MaxPerTicket = 16;

    // A connection the PC stopped using (network cut, program closed): anything unfinished is cancelled
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(2);

    public DbSessions(ServerPaths paths) => _paths = paths;

    public string Open(Ticket ticket)
    {
        if (_all.Values.Count(s => s.TicketId == ticket.Id) >= MaxPerTicket)
            throw new InvalidOperationException("Too many open connections from this PC.");

        // The connection knows who is signed in (activity log check) and refuses unsafe commands
        var factory = new DbConnectionFactory(ticket.Company.DbFile)
            { SessionUser = ticket.User, SessionRole = ticket.Role, Guarded = true };
        var conn = factory.Open(ticket.KeyHex);
        var cid = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _all[cid] = new DbSession(cid, ticket.Id, conn);
        return cid;
    }

    public DbSession Get(string cid, Ticket ticket)
    {
        if (!_all.TryGetValue(cid ?? "", out var s) || s.TicketId != ticket.Id)
            throw new KeyNotFoundException("This database connection was closed. Please try again.");
        s.LastUsedUtc = DateTime.UtcNow;
        return s;
    }

    public void Close(string cid, Ticket ticket)
    {
        if (_all.TryGetValue(cid ?? "", out var s) && s.TicketId == ticket.Id && _all.TryRemove(cid!, out _))
            lock (s) s.Dispose();
    }

    public void CloseAllFor(string ticketId)
    {
        foreach (var s in _all.Values.Where(s => s.TicketId == ticketId).ToList())
            if (_all.TryRemove(s.Cid, out _))
                lock (s) s.Dispose();
    }

    public int Sweep()
    {
        var old = _all.Values.Where(s => DateTime.UtcNow - s.LastUsedUtc > Idle).ToList();
        foreach (var s in old)
            if (_all.TryRemove(s.Cid, out _))
                lock (s) s.Dispose();
        return old.Count;
    }

    public int Count => _all.Count;
}

// Runs one command a PC sent, exactly as the program would run it on a single PC
public static class SqlRelay
{
    public const int MaxSqlLength = 200_000;
    public const int MaxParams = 999;

    public static ExecReply Execute(DbSession s, ExecRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Sql) || r.Sql.Length > MaxSqlLength)
            throw new ArgumentException("The command is empty or too long.");
        if ((r.Params?.Count ?? 0) > MaxParams)
            throw new ArgumentException("Too many values in one command.");

        lock (s)
        {
            using var cmd = s.Conn.CreateCommand();
            cmd.CommandText = r.Sql;
            cmd.Transaction = s.Tx;
            foreach (var p in r.Params ?? new List<SqlParam>())
                cmd.Parameters.AddWithValue(p.Name, RemoteValue.FromJson(p.Value) ?? DBNull.Value);

            switch (r.Mode)
            {
                case "nonquery":
                    return new ExecReply(cmd.ExecuteNonQuery(), null, null);

                case "scalar":
                    var scalar = cmd.ExecuteScalar();
                    return new ExecReply(-1, RemoteValue.ToJson(scalar), null, NoRow: scalar == null);

                case "reader":
                    var sets = new List<ResultSet>();
                    int affected;
                    using (var reader = cmd.ExecuteReader())
                    {
                        do
                        {
                            if (reader.FieldCount == 0) continue;
                            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
                            var types = Enumerable.Range(0, reader.FieldCount).Select(i => TypeOf(reader, i)).ToList();
                            var rows = new List<List<JsonNode?>>();
                            while (reader.Read())
                            {
                                var row = new List<JsonNode?>(reader.FieldCount);
                                for (var i = 0; i < reader.FieldCount; i++)
                                    row.Add(RemoteValue.ToJson(reader.GetValue(i)));
                                rows.Add(row);
                            }
                            sets.Add(new ResultSet(columns, types, rows));
                        } while (reader.NextResult());
                        affected = reader.RecordsAffected;
                    }
                    return new ExecReply(affected, null, sets);

                default:
                    throw new ArgumentException("Unknown way to run a command.");
            }
        }
    }

    public static void Begin(DbSession s, bool deferred)
    {
        lock (s)
        {
            if (s.Tx != null) throw new InvalidOperationException("A transaction is already open on this connection.");
            s.Tx = s.Conn.BeginTransaction(deferred);
        }
    }

    public static void Commit(DbSession s)
    {
        lock (s)
        {
            var tx = s.Tx ?? throw new InvalidOperationException("There is no open transaction.");
            tx.Commit();
            tx.Dispose();
            s.Tx = null;
        }
    }

    public static void Rollback(DbSession s)
    {
        lock (s)
        {
            var tx = s.Tx;
            if (tx == null) return;
            try { tx.Rollback(); } finally { tx.Dispose(); s.Tx = null; }
        }
    }

    // The column's declared type (e.g. INTEGER, TEXT), so the PC can tell what an empty value would have been
    private static string? TypeOf(IDataRecord reader, int i)
    {
        try { return reader.GetDataTypeName(i); } catch { return null; }
    }
}
