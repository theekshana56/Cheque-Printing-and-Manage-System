using System.Data;
using System.Globalization;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

public class ActivityLogService
{
    private readonly Func<IDbConnection> _open;

    public ActivityLogService(Func<IDbConnection> open) { _open = open; }

    // Newest first. 'sinceUtc' = only entries from that moment on (null = everything).
    public List<ActivityEntry> Query(DateTime? sinceUtc, bool riskyOnly, string? search, int limit = 2000)
    {
        using var conn = _open();
        var rows = conn.Query<LogRow>(
            @"SELECT id AS Id, at AS At, user_name AS UserName, pc_name AS PcName,
                     action AS Action, details AS Details
              FROM audit_log
              WHERE (@since IS NULL OR at >= @since)
              ORDER BY id DESC
              LIMIT @limit",
            new { since = sinceUtc?.ToUniversalTime().ToString("o"), limit });

        var list = new List<ActivityEntry>();
        foreach (var r in rows)
        {
            var (sentence, risky) = Describe(r.Action, r.Details);
            if (riskyOnly && !risky) continue;

            var entry = new ActivityEntry
            {
                Id = r.Id,
                When = ParseLocal(r.At),
                Who = Title(r.UserName),
                Pc = r.PcName ?? "",
                Sentence = sentence,
                IsRisky = risky
            };

            if (!string.IsNullOrWhiteSpace(search) && !Matches(entry, search.Trim())) continue;
            list.Add(entry);
        }
        return list;
    }

    // Is the whole log still untouched?
    public (bool Ok, long? BrokenAtId) Verify()
    {
        using var conn = _open();
        return new AuditWriter(conn).Verify();
    }

    // The same answer, quicker: only the entries added since the last full check (see AuditWriter.VerifyQuick)
    public (bool Ok, long? BrokenAtId) VerifyQuick()
    {
        using var conn = _open();
        return new AuditWriter(conn).VerifyQuick();
    }

    // ===== Turning log rows into sentences =====

    private static readonly HashSet<string> RiskyActions = new()
    {
        "LOGIN_FAILED", "USER_REMOVED", "USER_PASSWORD_RESET", "CHEQUE_VOIDED", "CHEQUE_REPRINTED", "CHEQUE_EDITED", "CHEQUE_BOOK_EDITED", "CHEQUE_BOOK_DELETED", "CHEQUE_DRAFT_DELETED", "CHEQUE_NUMBER_CHANGED", "ROLE_CHANGED", "ROLE_DELETED", "USER_ROLE_CHANGED",
        "BACKUP_RESTORED", "PASSWORD_RESET", "RECOVERY_USED"
    };

    internal static (string Text, bool Risky) Describe(string action, string? details)
    {
        var d = string.IsNullOrWhiteSpace(details) ? null : details.Trim();

        switch (action)
        {
            case "SETUP_COMPLETED":
                return (d == null ? "Set up the system" : "Set up the system for " + d, false);
            case "LOGIN":
                return ("Signed in", false);
            case "LOGOUT":
                return ("Signed out", false);
            case "LOGIN_FAILED":
                return ("Wrong password entered at sign-in", true);
            case "PAYEE_ADDED":
                return ("Added payee " + Q(d), false);
            case "PAYEE_EDITED":
                // Changing the name of a payee is worth a second look; changing a phone number is not
                if (d != null && d.Contains(" -> "))
                    return ("Changed payee name: " + d.Replace(" -> ", " \u2192 "), true);
                return ("Edited payee " + Q(d), false);
            case "PAYEES_IMPORTED":
                return ("Imported payees from a file: " + d, false);
            case "PAYEE_DEACTIVATED":
                return ("Deactivated payee " + Q(d), false);
            case "PAYEE_REACTIVATED":
                return ("Reactivated payee " + Q(d), false);
            case "AUTO_UPDATE_ON":
                return ("Turned on automatic updates of the main PC", false);
            case "AUTO_UPDATE_OFF":
                return ("Turned off automatic updates of the main PC", true);
            case "PAYEE_DELETED":
                return ("Deleted payee " + Q(d), true);
            case "BANK_ACCOUNT_ADDED":
                return ("Added bank account " + d, false);
            case "BANK_ACCOUNT_EDITED":
                return ("Edited bank account " + d, false);
            case "BANK_ACCOUNT_NUMBER_CHANGED":
                return ("Changed a bank account number: " + d, true);
            case "BANK_ACCOUNT_DEACTIVATED":
                return ("Deactivated bank account " + d, true);
            case "BANK_ACCOUNT_REACTIVATED":
                return ("Reactivated bank account " + d, false);
            case "ACCOUNT_NUMBER_VIEWED":
                return ("Viewed the full account number of " + d, false);
            case "USER_ADDED":
                return ("Added a user " + d, false);
            case "USER_REMOVED":
                return ("Removed the user " + d, true);
            case "USER_PASSWORD_RESET":
                return ("Gave a temporary password to " + d, true);
            case "CHEQUE_BOOK_ADDED":
                return ("Added cheque book " + d, false);
            case "CHEQUE_BOOK_DEACTIVATED":
                return ("Deactivated cheque book " + d, true);
            case "CHEQUE_BOOK_REACTIVATED":
                return ("Reactivated cheque book " + d, false);
            case "CHEQUE_BOOK_EDITED":
                return ("Changed the numbers of cheque book " + d, true);
            case "CHEQUE_BOOK_DELETED":
                return ("Deleted cheque book " + d, true);
            case "CHEQUE_CREATED":
                return ("Wrote cheque " + d, false);
            case "CHEQUE_EDITED":
                return ("Edited draft cheque " + d, false);
            case "CHEQUE_HANDWRITTEN":
                return ("Recorded a cheque written by hand " + d, false);
            case "AI_READING_ON":
                return ("Turned on reading cheque photos with AI: " + d, true);
            case "AI_READING_OFF":
                return ("Turned off reading cheque photos with AI", false);
            case "ROLE_ADDED":
                return ("Made a new user role: " + d, false);
            case "ROLE_CHANGED":
                return ("Changed what a user role may do: " + d, true);
            case "ROLE_DELETED":
                return ("Deleted the user role " + Q(d), true);
            case "USER_ROLE_CHANGED":
                return ("Gave a user another role: " + d, true);
            case "CHEQUE_NUMBER_CHANGED":
                return ("Changed the number of a draft cheque: " + d, true);
            case "CHEQUE_AUTO_CLEARED":
                return ("Cheque cleared automatically (not confirmed by the bank yet) " + d, false);
            case "CHEQUE_NOT_PAID_YET":
                return ("Marked not paid yet (it had been cleared automatically) " + d, true);
            case "CHEQUE_DETAILS_CHANGED":
                return ("Changed the invoice number or memo of cheque " + d, false);
            case "CHEQUE_FILE_ADDED":
                return ("Attached a file to cheque " + d, false);
            case "CHEQUE_FILE_REMOVED":
                return ("Removed a file from draft cheque " + d, false);
            case "CHEQUE_DRAFT_DELETED":
                return ("Deleted an unprinted draft cheque " + d, true);
            case "CHEQUE_DRAFT_VOIDED":
                return ("Voided an unprinted cheque " + d, false);
            case "CHEQUE_CLEARED":
                return ("Marked cheque cleared " + d, false);
            case "CHEQUE_RETURNED":
                return ("Cheque RETURNED by the bank " + d, true);
            case "CHEQUE_BANK_MARK_UNDONE":
                return ("Undid cleared/returned on cheque " + d, true);
            case "CHEQUE_APPROVED":
                return ("Approved large cheque " + d, false);
            case "CHEQUE_REPLACED":
                return ("Replaced a returned cheque: " + d, false);
            case "STATEMENT_IMPORTED":
                return ("Imported a bank statement: " + d, false);
            case "CHEQUE_VOIDED":
                return ("Voided a PRINTED cheque " + d, true);
            case "CHEQUE_LEAF_SPOILED":
                return ("Marked a cheque leaf as spoiled " + d, true);
            case "CHEQUE_PRINTED":
                return ("Printed cheque " + d, false);
            case "CHEQUE_REPRINTED":
                return ("Printed a cheque AGAIN (reprint) " + d, true);
            case "CHEQUE_TEST_PRINTED":
                return ("Test-printed a draft cheque " + d, false);
            case "CHEQUE_PRINT_SENT":
                return ("Sent a cheque to the printer " + d, false);
            case "PLANNED_PAYMENT_ADDED":
                return ("Planned a payment: " + d, false);
            case "PLANNED_PAYMENT_EDITED":
                return ("Changed a planned payment: " + d, false);
            case "PLANNED_PAYMENT_STOPPED":
                return ("Stopped a planned payment: " + d, false);
            case "PLANNED_PAYMENT_RESUMED":
                return ("Resumed a planned payment: " + d, false);
            case "PLANNED_PAYMENT_SKIPPED":
                return ("Skipped a planned payment: " + d, false);
            case "TEMPLATE_SAVED":
                return ("Changed the cheque layout of " + d, true);
            case "SCREEN_LOCKED":
                return ("The screen locked itself" + (d == null ? "" : ": " + d), false);
            case "SCREEN_UNLOCKED":
                return ("Unlocked the screen", false);
            case "UPDATE_STARTED":
                return ("Started a program update: " + d, true);
            case "PASSWORD_CHANGED":
                return ("Changed their own password", false);
            case "BOOK_ALIGNMENT_SET":
                return ("Adjusted the print alignment of a " + d, false);
            case "SETTINGS_CHANGED":
                return ("Changed a setting: " + d, true);
            case "DATABASE_VIEWED":
                return ("Opened the database viewer" + (d == null ? "" : ": " + d), true);
            case "BACKUP_CREATED":
                return ("Made a backup (" + d + ")", false);
            case "BACKUP_RESTORED":
                return ("Restored a backup. " + d, true);
            case "REPORT_EXPORTED":
                return ("Exported a report: " + d, false);
            default:
                var text = Humanize(action) + (d == null ? "" : ": " + d);
                return (text, RiskyActions.Contains(action));
        }
    }

    private static string Q(string? s) => "\u201C" + (s ?? "") + "\u201D";

    private static string Humanize(string action)
    {
        var s = action.Replace('_', ' ').ToLowerInvariant();
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    private static string Title(string? s)
        => string.IsNullOrWhiteSpace(s) ? "System" : char.ToUpperInvariant(s[0]) + s.Substring(1);

    private static DateTime ParseLocal(string at)
        => DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)
            ? t.ToLocalTime()
            : DateTime.MinValue;

    private static bool Matches(ActivityEntry e, string text)
        => e.Sentence.Contains(text, StringComparison.OrdinalIgnoreCase)
        || e.Who.Contains(text, StringComparison.OrdinalIgnoreCase)
        || e.Pc.Contains(text, StringComparison.OrdinalIgnoreCase);

    private class LogRow
    {
        public long Id { get; set; }
        public string At { get; set; } = "";
        public string? UserName { get; set; }
        public string? PcName { get; set; }
        public string Action { get; set; } = "";
        public string? Details { get; set; }
    }
}