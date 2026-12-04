using System.Data;
using System.Globalization;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

// User roles (like QuickBooks): the Admin makes roles and gives one to each user. The screens offer this to the
// Admin only; on the shared server the database also refuses anyone else.
public class RoleService
{
    private const string Dot = " \u00B7 ";
    public const int MaxNameLength = 40;
    private const string AdminUser = "admin";         // the Admin's sign-in name: never limited by a role

    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    public RoleService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    private const string SelectRoles = @"
        SELECT r.id AS Id, r.name AS Name, r.description AS Description, r.permissions AS PermissionText,
               r.max_amount_cents AS MaxAmountCents, r.is_builtin AS IsBuiltIn,
               (SELECT COUNT(*) FROM user_role_member m WHERE m.role_id = r.id) AS UserCount
        FROM user_role r";

    // The ready-made roles first (Accountant at the top), then the Admin's own, by name
    public List<UserRole> List()
    {
        using var conn = _open();
        return conn.Query<RoleRow>(SelectRoles + " ORDER BY r.is_builtin DESC, CASE WHEN r.name = 'Accountant' THEN 0 ELSE 1 END, r.name")
                   .Select(ToRole).ToList();
    }

    // user name -> role id, for the users who have a role other than the default
    public Dictionary<string, long> Members()
    {
        using var conn = _open();
        return conn.Query<(string User, long RoleId)>("SELECT user_name, role_id FROM user_role_member")
                   .ToDictionary(m => m.User, m => m.RoleId, StringComparer.OrdinalIgnoreCase);
    }

    // What this user may do: their role, or the Accountant role when they have none
    public UserAccess AccessFor(string userName)
    {
        using var conn = _open();
        return AccessFor(conn, null, userName);
    }

    internal static UserAccess AccessFor(IDbConnection conn, IDbTransaction? tx, string userName)
    {
        var row = RoleOf(conn, tx, userName);
        return row == null ? UserAccess.Standard : UserAccess.From(ToRole(row));
    }

    // The user's role: the one the Admin gave them, or the Accountant role (as it is set now) when they have none
    private static RoleRow? RoleOf(IDbConnection conn, IDbTransaction? tx, string userName)
        => conn.QuerySingleOrDefault<RoleRow>(
               SelectRoles + @" WHERE r.id = COALESCE((SELECT role_id FROM user_role_member WHERE user_name = @userName),
                                                      (SELECT id FROM user_role WHERE is_builtin = 1 AND name = 'Accountant'))",
               new { userName }, tx);

    // Used by the other services: stops what the user's role does not allow. The Admin is never limited.
    // A user with a saved role is held to it. A user without one (before the Admin opened the Users page) is held to
    // the Accountant role for what an accountant could always do; for the rest (such as cleared and returned) the
    // screens' own rules apply, as they always did.
    internal static void Require(IDbConnection conn, IDbTransaction? tx, string userName, string permission, long? amountCents = null)
    {
        if (string.Equals(userName, AdminUser, StringComparison.OrdinalIgnoreCase)) return;
        var saved = conn.QuerySingleOrDefault<RoleRow>(
            SelectRoles + " JOIN user_role_member m ON m.role_id = r.id WHERE m.user_name = @userName", new { userName }, tx);
        var row = saved ?? (Permissions.Standard.Contains(permission) ? RoleOf(conn, tx, userName) : null);
        if (row == null) return;                       // no roles in this database yet: the screens' own rules apply
        var access = UserAccess.From(ToRole(row));
        if (!access.Allows(permission))
            throw new InvalidOperationException(UserAccess.NotAllowed(access.RoleName, permission));
        if (amountCents is long cents && access.AmountProblem(cents) is { } problem)
            throw new InvalidOperationException(problem);
    }

    // True when the user has a role that allows this (used for what was the Admin's alone, such as approving)
    internal static bool Grants(IDbConnection conn, IDbTransaction? tx, string userName, string permission)
    {
        if (string.Equals(userName, AdminUser, StringComparison.OrdinalIgnoreCase)) return true;
        var row = RoleOf(conn, tx, userName);
        return row != null && Permissions.Split(row.PermissionText).Contains(permission);
    }

    // Adds a role (Id 0) or saves changes to one
    public long Save(UserRole role)
    {
        var name = (role.Name ?? "").Trim();
        if (name.Length == 0) throw new InvalidOperationException("Give the role a name.");
        if (name.Length > MaxNameLength) throw new InvalidOperationException($"A role name can be at most {MaxNameLength} letters.");
        if (role.MaxAmountCents is long max && max <= 0)
            throw new InvalidOperationException("The amount limit must be more than zero, or empty for no limit.");
        var description = string.IsNullOrWhiteSpace(role.Description) ? null : role.Description.Trim();
        var permissions = Permissions.Join(role.Permissions);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        if (conn.ExecuteScalar<long>("SELECT COUNT(*) FROM user_role WHERE name = @name AND id <> @id",
                                     new { name, id = role.Id }, tx) > 0)
            throw new InvalidOperationException($"There is already a role called \"{name}\".");

        var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        long id;
        if (role.Id == 0)
        {
            id = conn.ExecuteScalar<long>(
                @"INSERT INTO user_role (name, description, permissions, max_amount_cents, is_builtin, created_at)
                  VALUES (@name, @description, @permissions, @max, 0, @now); SELECT last_insert_rowid();",
                new { name, description, permissions, max = role.MaxAmountCents, now }, tx);
            new AuditWriter(conn).Write(_user, "ROLE_ADDED", $"{name}{Dot}{Describe(permissions, role.MaxAmountCents)}", tx);
        }
        else
        {
            var old = conn.QuerySingleOrDefault<RoleRow>(SelectRoles + " WHERE r.id = @id", new { id = role.Id }, tx)
                ?? throw new InvalidOperationException("This role no longer exists.");
            conn.Execute(
                @"UPDATE user_role SET name = @name, description = @description, permissions = @permissions,
                         max_amount_cents = @max, updated_at = @now WHERE id = @id",
                new { name, description, permissions, max = role.MaxAmountCents, now, id = role.Id }, tx);
            id = role.Id;
            new AuditWriter(conn).Write(_user, "ROLE_CHANGED",
                $"{old.Name}{(old.Name == name ? "" : " \u2192 " + name)}{Dot}" +
                $"was: {Describe(old.PermissionText, old.MaxAmountCents)}{Dot}now: {Describe(permissions, role.MaxAmountCents)}", tx);
        }
        tx.Commit();
        return id;
    }

    // Only a role the Admin made, and only when nobody has it
    public void Delete(long roleId)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var r = conn.QuerySingleOrDefault<RoleRow>(SelectRoles + " WHERE r.id = @roleId", new { roleId }, tx)
            ?? throw new InvalidOperationException("This role no longer exists.");
        if (r.IsBuiltIn) throw new InvalidOperationException("A ready-made role cannot be deleted. You can change what it allows.");
        if (r.UserCount > 0)
            throw new InvalidOperationException($"{r.UserCount} {(r.UserCount == 1 ? "user has" : "users have")} this role. Give them another role first.");
        conn.Execute("DELETE FROM user_role WHERE id = @roleId", new { roleId }, tx);
        new AuditWriter(conn).Write(_user, "ROLE_DELETED", r.Name, tx);
        tx.Commit();
    }

    // Gives a user a role
    public void Assign(string userName, string displayName, long roleId)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var r = conn.QuerySingleOrDefault<RoleRow>(SelectRoles + " WHERE r.id = @roleId", new { roleId }, tx)
            ?? throw new InvalidOperationException("This role no longer exists.");
        var before = AccessFor(conn, tx, userName).RoleName;

        conn.Execute("DELETE FROM user_role_member WHERE user_name = @userName", new { userName }, tx);
        conn.Execute("INSERT INTO user_role_member (user_name, role_id) VALUES (@userName, @roleId)", new { userName, roleId }, tx);

        if (!string.Equals(before, r.Name, StringComparison.OrdinalIgnoreCase))
            new AuditWriter(conn).Write(_user, "USER_ROLE_CHANGED", $"{displayName} ({userName}){Dot}{before} \u2192 {r.Name}", tx);
        tx.Commit();
    }

    // Users who were never given a role are written down with the Accountant role (what they have anyway), so
    // every user has a saved role and the counts on the roles are right. Called from the Admin's Users page.
    public void EnsureMembers(IEnumerable<string> userNames)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var accountant = conn.ExecuteScalar<long?>(
            "SELECT id FROM user_role WHERE is_builtin = 1 AND name = 'Accountant'", transaction: tx);
        if (accountant == null) return;
        foreach (var name in userNames.Where(n => !string.Equals(n, AdminUser, StringComparison.OrdinalIgnoreCase)))
            conn.Execute("INSERT OR IGNORE INTO user_role_member (user_name, role_id) VALUES (@name, @accountant)",
                         new { name, accountant }, tx);
        tx.Commit();
    }

    // A user who was removed loses their role too
    public void Forget(string userName)
    {
        using var conn = _open();
        conn.Execute("DELETE FROM user_role_member WHERE user_name = @userName", new { userName });
    }

    private static string Describe(string permissions, long? max)
    {
        var set = Permissions.Split(permissions);
        var what = set.Count == 0 ? "can only look" : string.Join(", ", Permissions.All.Where(p => set.Contains(p.Key)).Select(p => p.Label));
        return what + (max is long c ? $"; cheques up to {Money.Format(c)}" : "");
    }

    private static UserRole ToRole(RoleRow r) => new()
    {
        Id = r.Id,
        Name = r.Name,
        Description = r.Description,
        Permissions = Permissions.Split(r.PermissionText),
        MaxAmountCents = r.MaxAmountCents,
        IsBuiltIn = r.IsBuiltIn,
        UserCount = (int)r.UserCount
    };

    private class RoleRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string PermissionText { get; set; } = "";
        public long? MaxAmountCents { get; set; }
        public bool IsBuiltIn { get; set; }
        public long UserCount { get; set; }
    }
}
