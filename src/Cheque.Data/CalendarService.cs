using System.Data;
using System.Globalization;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

// The payment calendar: cheques by their date, and planned payments that still need a cheque
public class CalendarService
{
    private const string Dot = " · ";
    private const string Arrow = " → ";

    private const string SelectPlans = @"
        SELECT pp.id AS Id, pp.payee_id AS PayeeId, p.name AS PayeeName,
               pp.bank_account_id AS BankAccountId, a.bank_name AS BankName, a.account_no_last4 AS Last4,
               pp.amount_cents AS AmountCents, pp.first_date AS FirstDate, pp.repeat AS Repeat,
               pp.end_date AS EndDate, pp.remind_days AS RemindDays, pp.note AS Note, pp.is_active AS IsActive
        FROM planned_payment pp
        JOIN payee p ON p.id = pp.payee_id
        LEFT JOIN bank_account a ON a.id = pp.bank_account_id";

    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    public CalendarService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    // ===== Planned payments =====

    public List<PlannedPayment> ListPlanned(bool includeStopped)
    {
        using var conn = _open();
        var list = conn.Query<PlannedPayment>(
            SelectPlans + " WHERE (@all = 1 OR pp.is_active = 1) ORDER BY pp.is_active DESC, p.name",
            new { all = includeStopped ? 1 : 0 }).ToList();

        var done = DoneSet(conn);
        foreach (var plan in list)
        {
            var next = CalendarRules.Occurrences(plan, DateTime.Today.AddDays(-CalendarRules.OverdueLookBackDays),
                                                 DateTime.Today.AddYears(2))
                                    .FirstOrDefault(d => !done.Contains((plan.Id, CalendarRules.Day(d))));
            plan.NextText = !plan.IsActive ? "—"
                          : next == default ? "Finished"
                          : next < DateTime.Today ? CalendarRules.Day(next) + " (overdue)"
                          : CalendarRules.Day(next);
        }
        return list;
    }

    public PlannedPayment? GetPlanned(long id)
    {
        using var conn = _open();
        return conn.QuerySingleOrDefault<PlannedPayment>(SelectPlans + " WHERE pp.id = @id", new { id });
    }

    public long AddPlanned(PlannedPayment p)
    {
        Clean(p);
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var (payee, bank) = CheckLinks(conn, tx, p);

        var id = conn.ExecuteScalar<long>(
            @"INSERT INTO planned_payment (payee_id, bank_account_id, amount_cents, first_date, repeat, end_date,
                                           remind_days, note, is_active, created_by, created_at)
              VALUES (@PayeeId, @BankAccountId, @AmountCents, @FirstDate, @Repeat, @EndDate,
                      @RemindDays, @Note, 1, @user, @now);
              SELECT last_insert_rowid();",
            new { p.PayeeId, p.BankAccountId, p.AmountCents, p.FirstDate, p.Repeat, p.EndDate, p.RemindDays, p.Note,
                  user = _user, now = Now() }, tx);

        new AuditWriter(conn).Write(_user, "PLANNED_PAYMENT_ADDED",
            $"{payee}{Dot}{Money.Currency} {Money.Format(p.AmountCents)}{Dot}{Repeats.Label(p.Repeat).ToLowerInvariant()} " +
            $"from {p.FirstDate}{(bank == null ? "" : Dot + bank)}", tx);
        tx.Commit();
        return id;
    }

    public void UpdatePlanned(PlannedPayment p)
    {
        Clean(p);
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var old = conn.QuerySingleOrDefault<PlannedPayment>(SelectPlans + " WHERE pp.id = @Id", new { p.Id }, tx)
            ?? throw new InvalidOperationException("This planned payment no longer exists.");
        var (payee, bank) = CheckLinks(conn, tx, p);

        var changes = new List<string>();
        if (old.PayeeId != p.PayeeId) changes.Add($"payee {old.PayeeName}{Arrow}{payee}");
        if (old.AmountCents != p.AmountCents)
            changes.Add($"amount {Money.Format(old.AmountCents)}{Arrow}{Money.Format(p.AmountCents)}");
        if (old.FirstDate != p.FirstDate) changes.Add($"date {old.FirstDate}{Arrow}{p.FirstDate}");
        if (old.Repeat != p.Repeat) changes.Add($"repeat {Repeats.Label(old.Repeat)}{Arrow}{Repeats.Label(p.Repeat)}");
        if (old.EndDate != p.EndDate) changes.Add($"end {old.EndDate ?? "none"}{Arrow}{p.EndDate ?? "none"}");
        if (old.BankAccountId != p.BankAccountId) changes.Add($"account {old.BankText}{Arrow}{bank ?? "Any account"}");
        if (old.RemindDays != p.RemindDays) changes.Add($"reminder {old.RemindDays}{Arrow}{p.RemindDays} days before");
        if (old.Note != p.Note) changes.Add("note");
        if (changes.Count == 0) return;

        conn.Execute(
            @"UPDATE planned_payment SET payee_id = @PayeeId, bank_account_id = @BankAccountId, amount_cents = @AmountCents,
                     first_date = @FirstDate, repeat = @Repeat, end_date = @EndDate, remind_days = @RemindDays, note = @Note
              WHERE id = @Id", p, tx);

        new AuditWriter(conn).Write(_user, "PLANNED_PAYMENT_EDITED", $"{old.PayeeName}: {string.Join("; ", changes)}", tx);
        tx.Commit();
    }

    public void SetPlannedActive(long id, bool active)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var old = conn.QuerySingleOrDefault<PlannedPayment>(SelectPlans + " WHERE pp.id = @id", new { id }, tx)
            ?? throw new InvalidOperationException("This planned payment no longer exists.");
        if (old.IsActive == active) return;

        conn.Execute("UPDATE planned_payment SET is_active = @a WHERE id = @id", new { a = active ? 1 : 0, id }, tx);
        new AuditWriter(conn).Write(_user, active ? "PLANNED_PAYMENT_RESUMED" : "PLANNED_PAYMENT_STOPPED",
            $"{old.PayeeName}{Dot}{Money.Currency} {Money.Format(old.AmountCents)}{Dot}{Repeats.Label(old.Repeat).ToLowerInvariant()}", tx);
        tx.Commit();
    }

    // A cheque was written for this due date: it leaves the reminders
    public void MarkWritten(long plannedId, DateTime dueDate, long chequeId)
    {
        using var conn = _open();
        conn.Execute(
            @"INSERT OR IGNORE INTO planned_payment_done (planned_payment_id, due_date, outcome, cheque_id, done_by, done_at)
              VALUES (@plannedId, @day, 'WRITTEN', @chequeId, @user, @now)",
            new { plannedId, day = CalendarRules.Day(dueDate), chequeId, user = _user, now = Now() });
    }

    // This due date will not be paid by cheque (paid another way, or not needed this time)
    public void Skip(long plannedId, DateTime dueDate, string? note)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note != null && note.Length > 200) throw new InvalidOperationException("The note is too long (200 characters at most).");

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var plan = conn.QuerySingleOrDefault<PlannedPayment>(SelectPlans + " WHERE pp.id = @plannedId", new { plannedId }, tx)
            ?? throw new InvalidOperationException("This planned payment no longer exists.");
        var day = CalendarRules.Day(dueDate);

        var inserted = conn.Execute(
            @"INSERT OR IGNORE INTO planned_payment_done (planned_payment_id, due_date, outcome, note, done_by, done_at)
              VALUES (@plannedId, @day, 'SKIPPED', @note, @user, @now)",
            new { plannedId, day, note, user = _user, now = Now() }, tx);
        if (inserted == 0) return;      // already dealt with

        new AuditWriter(conn).Write(_user, "PLANNED_PAYMENT_SKIPPED",
            $"{plan.PayeeName}{Dot}{Money.Currency} {Money.Format(plan.AmountCents)}{Dot}due {day}" +
            (note == null ? "" : $" ({note})"), tx);
        tx.Commit();
    }

    // ===== The calendar =====

    // Everything between from and to: cheques by their date, and planned payments still waiting for a cheque
    public List<CalendarItem> Items(DateTime from, DateTime to)
    {
        using var conn = _open();
        var items = ChequeItems(conn, from, to);
        items.AddRange(VoidItems(conn, from, to));

        var done = DoneSet(conn);
        foreach (var plan in ActivePlans(conn))
            foreach (var d in CalendarRules.Occurrences(plan, from, to))
                if (!done.Contains((plan.Id, CalendarRules.Day(d))))
                    items.Add(PlannedItem(plan, d));

        return items.OrderBy(i => i.Date).ThenBy(i => i.PayeeName).ToList();
    }

    // What the reminder is about: planned payments inside their reminder time or overdue, drafts that are due,
    // and printed cheques dated in the next few days (the money must be in the bank)
    public List<CalendarItem> DueSoon(DateTime today, int chequeDays = 3)
    {
        today = today.Date;
        using var conn = _open();
        var items = ChequeItems(conn, today.AddDays(-CalendarRules.OverdueLookBackDays), today.AddDays(chequeDays))
            .Where(i => i.Kind == CalendarItem.Draft || i.Date >= today)
            .ToList();

        var done = DoneSet(conn);
        foreach (var plan in ActivePlans(conn))
        {
            var until = today.AddDays(plan.RemindDays);
            foreach (var d in CalendarRules.Occurrences(plan, today.AddDays(-CalendarRules.OverdueLookBackDays), until))
                if (!done.Contains((plan.Id, CalendarRules.Day(d))))
                    items.Add(PlannedItem(plan, d));
        }
        return items.OrderBy(i => i.Date).ThenBy(i => i.PayeeName).ToList();
    }

    // ===== Helpers =====

    private static CalendarItem PlannedItem(PlannedPayment plan, DateTime d) => new()
    {
        Date = d,
        Kind = d < DateTime.Today ? CalendarItem.Overdue : CalendarItem.Planned,
        PayeeName = plan.PayeeName,
        PayeeId = plan.PayeeId,
        AmountCents = plan.AmountCents,
        BankAccountId = plan.BankAccountId,
        BankText = plan.BankName == null ? null : plan.BankText,
        PlannedId = plan.Id,
        Note = plan.Note,
        RemindDays = plan.RemindDays
    };

    private static List<CalendarItem> ChequeItems(IDbConnection conn, DateTime from, DateTime to)
    {
        var rows = conn.Query<ChequeDateRow>(
            @"SELECT c.id AS Id, c.cheque_number AS Number, c.status AS Status, c.cheque_date AS ChequeDate,
                     c.amount_cents AS AmountCents, c.payee_id AS PayeeId, p.name AS PayeeName,
                     a.id AS BankAccountId, a.bank_name AS BankName, a.account_no_last4 AS Last4,
                     c.clear_status AS ClearStatus, c.clear_auto AS ClearAuto
              FROM cheque c
              JOIN cheque_book b ON b.id = c.cheque_book_id
              JOIN bank_account a ON a.id = b.bank_account_id
              LEFT JOIN payee p ON p.id = c.payee_id
              WHERE c.status IN ('DRAFT', 'PRINTED') AND c.cheque_date >= @from AND c.cheque_date <= @to",
            new { from = CalendarRules.Day(from), to = CalendarRules.Day(to) });

        var list = new List<CalendarItem>();
        foreach (var r in rows)
        {
            if (CalendarRules.ParseDay(r.ChequeDate) is not DateTime d) continue;
            list.Add(new CalendarItem
            {
                Date = d,
                Kind = r.Status == "PRINTED" ? CalendarItem.Printed : CalendarItem.Draft,
                PayeeName = r.PayeeName ?? "—",
                PayeeId = r.PayeeId,
                AmountCents = r.AmountCents ?? 0,
                BankAccountId = r.BankAccountId,
                BankText = $"{r.BankName} •••• {r.Last4}",
                ChequeId = r.Id,
                ChequeNumber = r.Number.ToString("D6"),
                ClearStatus = r.ClearStatus,
                ClearAuto = r.ClearAuto
            });
        }
        return list;
    }

    // Void cheques and spoiled leaves: on the cheque's date, or (a blank leaf has no date) on the day it was voided
    private static List<CalendarItem> VoidItems(IDbConnection conn, DateTime from, DateTime to)
    {
        var rows = conn.Query<ChequeDateRow>(
            @"SELECT c.id AS Id, c.cheque_number AS Number, c.status AS Status, c.cheque_date AS ChequeDate,
                     c.amount_cents AS AmountCents, c.payee_id AS PayeeId, p.name AS PayeeName,
                     a.id AS BankAccountId, a.bank_name AS BankName, a.account_no_last4 AS Last4,
                     c.void_reason AS VoidReason, c.void_note AS VoidNote, c.voided_at AS VoidedAt
              FROM cheque c
              JOIN cheque_book b ON b.id = c.cheque_book_id
              JOIN bank_account a ON a.id = b.bank_account_id
              LEFT JOIN payee p ON p.id = c.payee_id
              WHERE c.status = 'VOID'
                AND ((c.cheque_date >= @from AND c.cheque_date <= @to)
                     OR ((c.cheque_date IS NULL OR c.cheque_date = '') AND c.voided_at >= @wideFrom AND c.voided_at <= @wideTo))",
            new
            {
                from = CalendarRules.Day(from), to = CalendarRules.Day(to),
                wideFrom = CalendarRules.Day(from.AddDays(-1)), wideTo = CalendarRules.Day(to.AddDays(2))
            });

        var list = new List<CalendarItem>();
        foreach (var r in rows)
        {
            DateTime d;
            if (CalendarRules.ParseDay(r.ChequeDate) is DateTime cd) d = cd;
            else if (DateTime.TryParse(r.VoidedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
                d = at.ToLocalTime().Date;
            else continue;
            if (d < from.Date || d > to.Date) continue;

            var reason = ChequeRules.FindVoidReason(r.VoidReason)?.Text ?? r.VoidReason;
            list.Add(new CalendarItem
            {
                Date = d,
                Kind = CalendarItem.Void,
                PayeeName = r.PayeeName ?? "Spoiled leaf",
                PayeeId = r.PayeeId,
                AmountCents = r.AmountCents ?? 0,
                BankAccountId = r.BankAccountId,
                BankText = $"{r.BankName} •••• {r.Last4}",
                ChequeId = r.Id,
                ChequeNumber = r.Number.ToString("D6"),
                Note = string.Join(": ", new[] { reason, r.VoidNote }.Where(s => !string.IsNullOrWhiteSpace(s)))
            });
        }
        return list;
    }

    private static List<PlannedPayment> ActivePlans(IDbConnection conn)
        => conn.Query<PlannedPayment>(SelectPlans + " WHERE pp.is_active = 1").ToList();

    private static HashSet<(long, string)> DoneSet(IDbConnection conn)
        => conn.Query<(long, string)>("SELECT planned_payment_id, due_date FROM planned_payment_done").ToHashSet();

    private static void Clean(PlannedPayment p)
    {
        p.Note = string.IsNullOrWhiteSpace(p.Note) ? null : p.Note.Trim();
        p.EndDate = p.Repeat == Repeats.Once || string.IsNullOrWhiteSpace(p.EndDate) ? null : p.EndDate;
        var problem = CalendarRules.Problem(p);
        if (problem != null) throw new InvalidOperationException(problem);
    }

    private static (string Payee, string? Bank) CheckLinks(IDbConnection conn, IDbTransaction tx, PlannedPayment p)
    {
        var payee = conn.QuerySingleOrDefault<string>("SELECT name FROM payee WHERE id = @PayeeId", new { p.PayeeId }, tx)
            ?? throw new InvalidOperationException("This payee no longer exists.");

        string? bank = null;
        if (p.BankAccountId is long accountId)
        {
            var a = conn.QuerySingleOrDefault<AccountRow>(
                "SELECT bank_name AS BankName, account_no_last4 AS Last4, is_active AS IsActive FROM bank_account WHERE id = @accountId",
                new { accountId }, tx)
                ?? throw new InvalidOperationException("This bank account no longer exists.");
            if (!a.IsActive) throw new InvalidOperationException("This bank account is deactivated.");
            bank = $"{a.BankName} ****{a.Last4}";
        }
        return (payee, bank);
    }

    private static string Now() => DateTime.UtcNow.ToString("o");

    private class ChequeDateRow
    {
        public long Id { get; set; }
        public int Number { get; set; }
        public string Status { get; set; } = "";
        public string? ChequeDate { get; set; }
        public long? AmountCents { get; set; }
        public long? PayeeId { get; set; }
        public string? PayeeName { get; set; }
        public long BankAccountId { get; set; }
        public string BankName { get; set; } = "";
        public string? Last4 { get; set; }
        public string? VoidReason { get; set; }
        public string? VoidNote { get; set; }
        public string? VoidedAt { get; set; }
        public string? ClearStatus { get; set; }
        public bool ClearAuto { get; set; }
    }

    private class AccountRow
    {
        public string BankName { get; set; } = "";
        public string? Last4 { get; set; }
        public bool IsActive { get; set; }
    }
}
