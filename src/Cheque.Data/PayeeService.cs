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

    // A payee whose name is on a cheque is switched off, not deleted, so old cheques keep their history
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

    // ===== Deleting a payee (like QuickBooks: a name used on a cheque cannot be deleted, only made inactive) =====

    public const string AdminUser = "admin";

    // What still uses this payee. Drafts never sent to the printer can be deleted, so they only block for now;
    // a printed or void cheque is a permanent record and blocks for good.
    public PayeeUsage Usage(long id)
    {
        using var conn = _open();
        return Usage(conn, id, null);
    }

    private static PayeeUsage Usage(IDbConnection conn, long id, IDbTransaction? tx)
    {
        var u = conn.QuerySingle<PayeeUsage>(
            @"SELECT
                (SELECT COUNT(*) FROM cheque WHERE payee_id = @id AND status = 'DRAFT' AND print_sent_at IS NULL) AS drafts,
                (SELECT COUNT(*) FROM cheque WHERE payee_id = @id AND (status <> 'DRAFT' OR print_sent_at IS NOT NULL)) AS records,
                (SELECT COUNT(*) FROM planned_payment WHERE payee_id = @id) AS plans",
            new { id }, tx);
        return u;
    }

    // Deletes a payee for good. Only the Admin can do it, and only when no cheque carries the name.
    // Their planned payments (Calendar) go with them; the activity log and the change history keep the name.
    public void Delete(long id)
    {
        if (_user != AdminUser) throw new InvalidOperationException("Only the Admin can delete a payee.");

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var name = conn.QuerySingleOrDefault<string>(
            "SELECT name FROM payee WHERE id = @id", new { id }, tx)
            ?? throw new InvalidOperationException("This payee no longer exists.");

        var u = Usage(conn, id, tx);
        if (u.Records > 0)
            throw new InvalidOperationException(
                $"\u201c{name}\u201d cannot be deleted: {u.Records} printed or void cheque(s) carry this name, " +
                "and those are permanent records. Deactivate the payee instead.");
        if (u.Drafts > 0)
            throw new InvalidOperationException(
                $"\u201c{name}\u201d still has {u.Drafts} draft cheque(s). Delete those drafts first " +
                "(or change them to another payee), then delete the payee.");

        conn.Execute(
            @"DELETE FROM planned_payment_done WHERE planned_payment_id IN (SELECT id FROM planned_payment WHERE payee_id = @id);
              DELETE FROM planned_payment WHERE payee_id = @id;
              DELETE FROM payee WHERE id = @id;", new { id }, tx);

        new AuditWriter(conn).Write(_user, "PAYEE_DELETED",
            u.Plans > 0 ? $"{name} (with {u.Plans} planned payment(s))" : name, tx);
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