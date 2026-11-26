using System.Data;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

public class DashboardService
{
    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    public DashboardService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    public DashboardData Load(bool includeAdminParts)
    {
        var since = DateTime.Today.ToUniversalTime();      // midnight, local time
        var sinceText = since.ToString("o");
        var data = new DashboardData();
        int activeAccounts;

        using (var conn = _open())
        {
            data.DraftsWaiting = conn.ExecuteScalar<int>("SELECT COUNT(*) FROM cheque WHERE status = 'DRAFT'");

            data.VoidedToday = conn.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM cheque WHERE status = 'VOID' AND voided_at >= @sinceText", new { sinceText });

            var printed = conn.QuerySingle<PrintedRow>(
                @"SELECT COUNT(DISTINCT cp.cheque_id) AS Count, IFNULL(SUM(c.amount_cents), 0) AS Cents
                  FROM cheque_print cp JOIN cheque c ON c.id = cp.cheque_id
                  WHERE cp.kind = 'REAL' AND cp.reprint_reason IS NULL      -- a reprint is not a new cheque
                    AND cp.printed_at >= @sinceText", new { sinceText });
            data.PrintedToday = printed.Count;
            data.PrintedTodayCents = printed.Cents;

            activeAccounts = conn.ExecuteScalar<int>("SELECT COUNT(*) FROM bank_account WHERE is_active = 1");
        }

        // Helpful alerts
        var books = new ChequeService(_open, _user).OpenBooks();
        if (activeAccounts == 0)
        {
            data.Alerts.Add("Add a bank account (Bank accounts, in the menu) to get started.");
        }
        else if (books.Count == 0)
        {
            data.Alerts.Add("There is no cheque book with unused numbers. Add a new cheque book before writing cheques.");
        }
        else
        {
            foreach (var account in books.GroupBy(b => b.AccountText))
            {
                var left = account.Sum(b => b.Left);
                if (left <= 5)
                    data.Alerts.Add($"{account.Key}: only {left} {(left == 1 ? "leaf" : "leaves")} left " +
                                    $"(next cheque {account.Min(b => b.NextNumber):D6}). Order a new cheque book soon.");
            }
        }

        DateTime? lastBackup;
        using (var c = _open()) lastBackup = BackupService.LastBackupUtc(c);
        if (lastBackup == null)
            data.BackupReminder = "No backup has been made yet. Open Backup in the menu and back up now.";
        else if (DateTime.UtcNow - lastBackup.Value > TimeSpan.FromDays(7))
            data.BackupReminder = $"The last backup was {(int)(DateTime.UtcNow - lastBackup.Value).TotalDays} days ago. Please make a new backup.";

        if (includeAdminParts)
        {
            var log = new ActivityLogService(_open);
            data.NeedAttentionToday = log.Query(since, true, null).Count;
            data.Recent = log.Query(null, false, null, 8);

            var check = log.VerifyQuick();          // the full check runs on the Activity log page
            data.LogChecked = true;
            data.LogOk = check.Ok;
            data.LogBrokenAt = check.BrokenAtId;
        }

        return data;
    }

    private class PrintedRow
    {
        public int Count { get; set; }
        public long Cents { get; set; }
    }
}