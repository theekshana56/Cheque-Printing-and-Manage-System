using System.Data;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

// The notifications list. Shared by everyone on this database; each person has their own "read" marks.
public class NotificationService
{
    public const int KeepDays = 90;

    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    public NotificationService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    // Adds a notification once: true when it is new, false when the same key was already there
    public bool Add(string kind, string key, string title, string body)
    {
        using var conn = _open();
        return conn.Execute(
            @"INSERT OR IGNORE INTO notification (kind, key, title, body, created_at)
              VALUES (@kind, @key, @title, @body, @now)",
            new { kind, key, title = Cut(title, 200), body = Cut(body, 1000), now = Now() }) > 0;
    }

    public List<NotificationItem> List(bool unreadOnly = false, string? kind = null, int limit = 200)
    {
        using var conn = _open();
        return conn.Query<NotificationItem>(
            @"SELECT n.id AS Id, n.kind AS Kind, n.key AS Key, n.title AS Title, n.body AS Body,
                     n.created_at AS CreatedAt, n.resolved_at AS ResolvedAt,
                     CASE WHEN r.notification_id IS NULL THEN 0 ELSE 1 END AS IsRead
              FROM notification n
              LEFT JOIN notification_read r ON r.notification_id = n.id AND r.user_name = @user
              WHERE (@kind IS NULL OR n.kind = @kind)
                AND (@unreadOnly = 0 OR (r.notification_id IS NULL AND n.resolved_at IS NULL))
              ORDER BY n.id DESC
              LIMIT @limit",
            new { user = _user, kind, unreadOnly = unreadOnly ? 1 : 0, limit }).ToList();
    }

    // What the red number in the menu shows: not read, and still needing something
    public int UnreadCount()
    {
        using var conn = _open();
        return conn.ExecuteScalar<int>(
            @"SELECT COUNT(*) FROM notification n
              WHERE n.resolved_at IS NULL
                AND NOT EXISTS (SELECT 1 FROM notification_read r WHERE r.notification_id = n.id AND r.user_name = @user)",
            new { user = _user });
    }

    public void MarkRead(long id)
    {
        using var conn = _open();
        conn.Execute(
            @"INSERT OR IGNORE INTO notification_read (notification_id, user_name, read_at)
              SELECT id, @user, @now FROM notification WHERE id = @id",
            new { id, user = _user, now = Now() });
    }

    public void MarkAllRead()
    {
        using var conn = _open();
        conn.Execute(
            @"INSERT OR IGNORE INTO notification_read (notification_id, user_name, read_at)
              SELECT id, @user, @now FROM notification",
            new { user = _user, now = Now() });
    }

    // Payment reminders that are no longer due (a cheque was written, the plan was skipped or stopped) become "Done"
    public int ResolvePayments(IEnumerable<string> stillDueKeys)
    {
        var due = stillDueKeys.ToHashSet();
        using var conn = _open();
        var open = conn.Query<(long Id, string Key)>(
            "SELECT id, key FROM notification WHERE kind = 'PAYMENT' AND resolved_at IS NULL").ToList();
        var done = open.Where(n => !due.Contains(n.Key)).Select(n => n.Id).ToList();
        if (done.Count > 0)
            conn.Execute("UPDATE notification SET resolved_at = @now WHERE id IN @done", new { now = Now(), done });
        return done.Count;
    }

    // Once this version (or a later one) is installed, older "new version" notices are done
    public void ResolveUpdates(string installedVersion)
    {
        using var conn = _open();
        var open = conn.Query<(long Id, string Key)>(
            "SELECT id, key FROM notification WHERE kind = 'UPDATE' AND resolved_at IS NULL").ToList();
        var done = open.Where(n => !UpdateRules.IsNewer(n.Key.Replace("update|", ""), installedVersion))
                       .Select(n => n.Id).ToList();
        if (done.Count > 0)
            conn.Execute("UPDATE notification SET resolved_at = @now WHERE id IN @done", new { now = Now(), done });
    }

    // Old notifications that are finished or read by now are removed, so the list stays short
    public void Tidy()
    {
        var before = DateTime.UtcNow.AddDays(-KeepDays).ToString("o");
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var old = conn.Query<long>(
            @"SELECT id FROM notification
              WHERE created_at < @before
                AND (resolved_at IS NOT NULL OR EXISTS (SELECT 1 FROM notification_read r WHERE r.notification_id = notification.id))",
            new { before }, tx).ToList();
        if (old.Count > 0)
        {
            conn.Execute("DELETE FROM notification_read WHERE notification_id IN @old", new { old }, tx);
            conn.Execute("DELETE FROM notification WHERE id IN @old", new { old }, tx);
        }
        tx.Commit();
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
    private static string Now() => DateTime.UtcNow.ToString("o");
}
