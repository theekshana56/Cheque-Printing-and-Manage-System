using System.Data;
using Cheque.Core;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Cheque.Data;

public class PayeeService
{
    private const string DuplicateMessage = "A payee with this name already exists.";

    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    static PayeeService() { DefaultTypeMap.MatchNamesWithUnderscores = true; }

    public PayeeService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    public List<Payee> Search(string? text, bool includeInactive)
    {
        using var conn = _open();
        var like = "%" + (text ?? "").Trim() + "%";
        return conn.Query<Payee>(
            @"SELECT id, name, contact, email, notes, is_active FROM payee
              WHERE (name LIKE @like OR IFNULL(contact, '') LIKE @like OR IFNULL(email, '') LIKE @like)
                AND (@all = 1 OR is_active = 1)
              ORDER BY name",
            new { like, all = includeInactive ? 1 : 0 }).ToList();
    }

    public long Add(Payee p)
    {
        Validate(p);
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var now = DateTime.UtcNow.ToString("o");

        long id;
        try
        {
            id = conn.ExecuteScalar<long>(
                @"INSERT INTO payee (name, contact, email, notes, is_active, created_at, updated_at)
                  VALUES (@Name, @Contact, @Email, @Notes, 1, @now, @now);
                  SELECT last_insert_rowid();",
                new { p.Name, p.Contact, p.Email, p.Notes, now }, tx);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new InvalidOperationException(DuplicateMessage);
        }

        new AuditWriter(conn).Write(_user, "PAYEE_ADDED", p.Name, tx);
        tx.Commit();
        return id;
    }

    public class ImportResult
    {
        public int Added { get; set; }
        public int AlreadyExisted { get; set; }
    }

    // Adds many payees at once. Names that already exist (in any case) are left as they are. All or nothing.
    public ImportResult Import(IEnumerable<Payee> payees, string sourceName)
    {
        var list = payees.ToList();
        foreach (var p in list) Validate(p);

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var audit = new AuditWriter(conn);
        var now = DateTime.UtcNow.ToString("o");
        var result = new ImportResult();

        foreach (var p in list)
        {
            var exists = conn.ExecuteScalar<long>("SELECT COUNT(*) FROM payee WHERE name = @Name", new { p.Name }, tx) > 0;
            if (exists) { result.AlreadyExisted++; continue; }

            conn.Execute(
                @"INSERT INTO payee (name, contact, email, notes, is_active, created_at, updated_at)
                  VALUES (@Name, @Contact, @Email, @Notes, 1, @now, @now)",
                new { p.Name, p.Contact, p.Email, p.Notes, now }, tx);
            audit.Write(_user, "PAYEE_ADDED", p.Name, tx);
            result.Added++;
        }

        audit.Write(_user, "PAYEES_IMPORTED",
            $"{result.Added} added, {result.AlreadyExisted} already existed ({sourceName})", tx);
        tx.Commit();
        return result;
    }

    public void Update(Payee p)
    {
        Validate(p);
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var old = conn.QuerySingleOrDefault<Payee>(
            "SELECT id, name, contact, email, notes, is_active FROM payee WHERE id = @Id",
            new { p.Id }, tx)
            ?? throw new InvalidOperationException("This payee no longer exists.");

        try
        {
            conn.Execute(
                @"UPDATE payee SET name = @Name, contact = @Contact, email = @Email, notes = @Notes, updated_at = @now
                  WHERE id = @Id",
                new { p.Name, p.Contact, p.Email, p.Notes, p.Id, now = DateTime.UtcNow.ToString("o") }, tx);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new InvalidOperationException(DuplicateMessage);
        }

        var details = old.Name == p.Name ? p.Name : $"{old.Name} -> {p.Name}";
        if (old.Email != p.Email) details += $" (email {old.Email ?? "none"} -> {p.Email ?? "none"})";
        new AuditWriter(conn).Write(_user, "PAYEE_EDITED", details, tx);
        tx.Commit();
    }

    // Payees are never deleted, only switched off, so old cheques keep their history
    public void SetActive(long id, bool active)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var name = conn.QuerySingleOrDefault<string>(
            "SELECT name FROM payee WHERE id = @id", new { id }, tx)
            ?? throw new InvalidOperationException("This payee no longer exists.");

        conn.Execute(
            "UPDATE payee SET is_active = @a, updated_at = @now WHERE id = @id",
            new { a = active ? 1 : 0, now = DateTime.UtcNow.ToString("o"), id }, tx);

        new AuditWriter(conn).Write(_user, active ? "PAYEE_REACTIVATED" : "PAYEE_DEACTIVATED", name, tx);
        tx.Commit();
    }

    private static void Validate(Payee p)
    {
        if (string.IsNullOrWhiteSpace(p.Name))
            throw new InvalidOperationException("Please enter the payee's name.");
        if (p.Name.Length > 120)
            throw new InvalidOperationException("The name is too long (120 characters at most).");
        p.Email = string.IsNullOrWhiteSpace(p.Email) ? null : p.Email.Trim().ToLowerInvariant();
        if (p.Email != null && !EmailRules.IsAddress(p.Email))
            throw new InvalidOperationException("The email address does not look right. Example: accounts@supplier.lk");
    }
}