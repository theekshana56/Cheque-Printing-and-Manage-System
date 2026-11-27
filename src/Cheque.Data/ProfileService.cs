using System.Data;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

// Profiles (job title, contact details, photo), kept inside the encrypted database.
// Every change is written to the activity log.
public class ProfileService
{
    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    private const string Select =
        "SELECT user_name AS UserName, job_title AS JobTitle, email AS Email, phone AS Phone, photo AS Photo FROM user_profile";

    public ProfileService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    // Always returns a profile; an empty one if nothing was saved yet
    public UserProfile Get(string userName)
    {
        using var conn = _open();
        return conn.QuerySingleOrDefault<UserProfile>(Select + " WHERE user_name = @userName", new { userName })
               ?? new UserProfile { UserName = userName };
    }

    public Dictionary<string, UserProfile> All()
    {
        using var conn = _open();
        return conn.Query<UserProfile>(Select).ToDictionary(p => p.UserName);
    }

    // who: "Nimal Perera (nimal)" for the activity log. nameChange: "Nimal → Nimal Perera" if the name was changed too.
    public void Save(UserProfile p, string who, string? nameChange = null)
    {
        ProfileRules.Clean(p);
        var problem = ProfileRules.Problem(p);
        if (problem != null) throw new ArgumentException(problem);

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var old = conn.QuerySingleOrDefault<UserProfile>(Select + " WHERE user_name = @UserName", new { p.UserName }, tx)
                  ?? new UserProfile { UserName = p.UserName };

        var changes = new List<string>();
        if (nameChange != null) changes.Add("name " + nameChange);
        if (old.JobTitle != p.JobTitle) changes.Add($"job title {old.JobTitle ?? "none"} → {p.JobTitle ?? "none"}");
        if (old.Email != p.Email) changes.Add($"email {old.Email ?? "none"} → {p.Email ?? "none"}");
        if (old.Phone != p.Phone) changes.Add($"phone {old.Phone ?? "none"} → {p.Phone ?? "none"}");
        if (!SameBytes(old.Photo, p.Photo))
            changes.Add(p.Photo == null ? "photo removed" : old.Photo == null ? "photo added" : "photo changed");
        if (changes.Count == 0) return;

        conn.Execute(
            @"INSERT INTO user_profile (user_name, job_title, email, phone, photo, updated_by, updated_at)
              VALUES (@UserName, @JobTitle, @Email, @Phone, @Photo, @by, @at)
              ON CONFLICT(user_name) DO UPDATE SET job_title = excluded.job_title, email = excluded.email,
                     phone = excluded.phone, photo = excluded.photo,
                     updated_by = excluded.updated_by, updated_at = excluded.updated_at",
            new { p.UserName, p.JobTitle, p.Email, p.Phone, p.Photo, by = _user, at = DateTime.UtcNow.ToString("o") }, tx);

        new AuditWriter(conn).Write(_user, "USER_PROFILE_CHANGED", $"{who}: {string.Join("; ", changes)}", tx);
        tx.Commit();
    }

    // When a person is removed, their profile and photo go too (their actions stay in the activity log)
    public void Delete(string userName)
    {
        using var conn = _open();
        conn.Execute("DELETE FROM user_profile WHERE user_name = @userName", new { userName });
    }

    private static bool SameBytes(byte[]? a, byte[]? b)
        => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);
}
