using System.Data;
using System.Globalization;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

// Loads everything the Find window searches, in one go (a few thousand rows load in a few milliseconds),
// and remembers each person's recent searches and recently opened items.
public class FindService
{
    private const string Dot = "  ·  ";
    private const int RecentCount = 6;
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    public FindService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    public List<FindEntry> LoadAll()
    {
        var list = new List<FindEntry>();
        using (var conn = _open())
        {
            list.AddRange(Cheques(conn));
            list.AddRange(Payees(conn));
            list.AddRange(Accounts(conn));
        }
        list.AddRange(Plans());
        return list;
    }

    // ===== Recent searches and items (kept per person, inside the encrypted database) =====

    public List<string> RecentSearches() => ReadList("find_searches:" + _user);
    public List<string> RecentItems() => ReadList("find_items:" + _user);

    public void Remember(string? search, string? itemKey)
    {
        using var conn = _open();
        if (!string.IsNullOrWhiteSpace(search)) Push(conn, "find_searches:" + _user, search.Trim());
        if (!string.IsNullOrWhiteSpace(itemKey)) Push(conn, "find_items:" + _user, itemKey);
    }

    public void ForgetSearches()
    {
        using var conn = _open();
        conn.Execute("DELETE FROM app_setting WHERE setting_key = @key", new { key = "find_searches:" + _user });
    }

    public void ForgetItems()
    {
        using var conn = _open();
        conn.Execute("DELETE FROM app_setting WHERE setting_key = @key", new { key = "find_items:" + _user });
    }

    private List<string> ReadList(string key)
    {
        using var conn = _open();
        var text = conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = @key", new { key });
        return (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static void Push(IDbConnection conn, string key, string value)
    {
        value = value.Replace('\n', ' ').Replace('\r', ' ');
        if (value.Length > 120) value = value[..120];
        var text = conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = @key", new { key });
        var list = (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                               .Where(v => !string.Equals(v, value, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Insert(0, value);
        conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES (@key, @value)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
            new { key, value = string.Join("\n", list.Take(RecentCount)) });
    }

    // ===== Loading =====

    private static IEnumerable<FindEntry> Cheques(IDbConnection conn)
    {
        var rows = conn.Query<ChequeRowLite>(
            @"SELECT c.id AS Id, c.cheque_number AS Number, c.status AS Status, c.cheque_date AS ChequeDate,
                     c.amount_cents AS AmountCents, c.payee_id AS PayeeId, p.name AS PayeeName,
                     a.id AS BankAccountId, a.bank_name AS BankName, a.account_name AS AccountName,
                     a.account_no_last4 AS Last4, c.void_reason AS VoidReason, c.void_note AS VoidNote,
                     c.voided_at AS VoidedAt, c.created_by AS CreatedBy,
                     c.invoice_ref AS InvoiceRef, c.po_number AS PoNumber, c.memo AS Memo,
                     c.clear_status AS ClearStatus, c.clear_auto AS ClearAuto
              FROM cheque c
              JOIN cheque_book b ON b.id = c.cheque_book_id
              JOIN bank_account a ON a.id = b.bank_account_id
              LEFT JOIN payee p ON p.id = c.payee_id");

        foreach (var r in rows)
        {
            var date = CalendarRules.ParseDay(r.ChequeDate);
            if (date == null && DateTime.TryParse(r.VoidedAt, En, DateTimeStyles.RoundtripKind, out var at))
                date = at.ToLocalTime().Date;

            var number = r.Number.ToString("D6", En);
            var title = r.PayeeName ?? (r.Status == "VOID" ? "Spoiled leaf" : "No payee");
            var reason = r.Status == "VOID" ? ChequeRules.FindVoidReason(r.VoidReason)?.Text ?? r.VoidReason : null;
            var bank = $"{r.BankName} •••• {r.Last4}";

            var sub = new List<string> { "No. " + number };
            if (date != null) sub.Add(date.Value.ToString("d MMM yyyy", En));
            sub.Add(bank);
            if (!string.IsNullOrWhiteSpace(r.InvoiceRef)) sub.Add("Inv. " + r.InvoiceRef);
            if (!string.IsNullOrWhiteSpace(r.PoNumber)) sub.Add("P.O. " + r.PoNumber);
            // What the bank did, so typing "returned" or "cleared" finds them
            var atBank = r.ClearStatus == "CLEARED" ? (r.ClearAuto ? "cleared (auto)" : "cleared")
                       : r.ClearStatus == "RETURNED" ? "returned"
                       : r.Status == "PRINTED" ? "waiting to clear"
                       : null;
            if (atBank != null) sub.Add(atBank);
            if (reason != null) sub.Add(reason + (string.IsNullOrWhiteSpace(r.VoidNote) ? "" : ": " + r.VoidNote));

            yield return new FindEntry
            {
                Kind = FindKinds.Cheque,
                Id = r.Id,
                Title = title,
                Subtitle = string.Join(Dot, sub),
                Status = r.Status,
                Number = r.Number,
                AmountCents = r.AmountCents,
                Date = date,
                PayeeId = r.PayeeId,
                BankAccountId = r.BankAccountId,
                TitleWords = Finder.Words(title),
                Words = Finder.Words(title, number, r.BankName, r.AccountName, r.Last4,
                                     date?.ToString("yyyy-MM-dd", En), reason, r.VoidNote, r.CreatedBy, r.InvoiceRef, r.PoNumber, r.Memo,
                                     atBank, atBank == null ? null : atBank.StartsWith("cleared") ? "paid" + (r.ClearAuto ? " auto" : "")
                                                         : atBank == "returned" ? "bounced dishonoured" : "uncleared pending")
            };
        }
    }

    private static IEnumerable<FindEntry> Payees(IDbConnection conn)
    {
        var rows = conn.Query<PayeeRowLite>(
            @"SELECT p.id AS Id, p.name AS Name, p.contact AS Contact, p.notes AS Notes, p.is_active AS IsActive,
                     COUNT(c.id) AS Cheques, MAX(c.cheque_date) AS LastDate
              FROM payee p
              LEFT JOIN cheque c ON c.payee_id = p.id AND c.status <> 'VOID'
              GROUP BY p.id, p.name, p.contact, p.notes, p.is_active");

        foreach (var r in rows)
        {
            var last = CalendarRules.ParseDay(r.LastDate);
            var sub = new List<string>();
            if (!string.IsNullOrWhiteSpace(r.Contact)) sub.Add(r.Contact!);
            sub.Add(r.Cheques == 0 ? "No cheques yet" : $"{r.Cheques} {(r.Cheques == 1 ? "cheque" : "cheques")}");
            if (last != null) sub.Add("last " + last.Value.ToString("d MMM yyyy", En));

            yield return new FindEntry
            {
                Kind = FindKinds.Payee,
                Id = r.Id,
                Title = r.Name,
                Subtitle = string.Join(Dot, sub),
                Status = r.IsActive ? "ACTIVE" : "INACTIVE",
                Date = last,
                PayeeId = r.Id,
                TitleWords = Finder.Words(r.Name),
                Words = Finder.Words(r.Name, r.Contact, r.Notes)
            };
        }
    }

    private static IEnumerable<FindEntry> Accounts(IDbConnection conn)
    {
        var rows = conn.Query<BankAccount>(
            @"SELECT id AS Id, bank_name AS BankName, branch AS Branch, account_name AS AccountName,
                     account_no_last4 AS Last4, is_active AS IsActive FROM bank_account");

        foreach (var a in rows)
        {
            var sub = new[] { a.AccountName, a.Branch, a.NumberMasked }.Where(s => !string.IsNullOrWhiteSpace(s));
            yield return new FindEntry
            {
                Kind = FindKinds.Account,
                Id = a.Id,
                Title = a.BankName,
                Subtitle = string.Join(Dot, sub),
                Status = a.IsActive ? "ACTIVE" : "INACTIVE",
                BankAccountId = a.Id,
                TitleWords = Finder.Words(a.BankName),
                Words = Finder.Words(a.BankName, a.AccountName, a.Branch, a.Last4)
            };
        }
    }

    private IEnumerable<FindEntry> Plans()
    {
        foreach (var p in new CalendarService(_open, _user).ListPlanned(includeStopped: true))
        {
            var next = p.NextText.Length >= 10 ? CalendarRules.ParseDay(p.NextText[..10]) : null;
            var sub = new List<string> { p.RepeatText };
            if (next != null) sub.Add((p.NextText.Contains("overdue") ? "overdue since " : "next ") + next.Value.ToString("d MMM yyyy", En));
            else if (p.IsActive && p.NextText == "Finished") sub.Add("finished");
            sub.Add(p.BankText);

            yield return new FindEntry
            {
                Kind = FindKinds.Plan,
                Id = p.Id,
                Title = p.PayeeName,
                Subtitle = string.Join(Dot, sub),
                Status = p.IsActive ? "ACTIVE" : "STOPPED",
                AmountCents = p.AmountCents,
                Date = next,
                PayeeId = p.PayeeId,
                BankAccountId = p.BankAccountId,
                TitleWords = Finder.Words(p.PayeeName),
                Words = Finder.Words(p.PayeeName, p.Note, Repeats.Label(p.Repeat), p.BankName, p.Last4)
            };
        }
    }

    private class ChequeRowLite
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
        public string? AccountName { get; set; }
        public string? Last4 { get; set; }
        public string? VoidReason { get; set; }
        public string? VoidNote { get; set; }
        public string? VoidedAt { get; set; }
        public string? CreatedBy { get; set; }
        public string? InvoiceRef { get; set; }
        public string? PoNumber { get; set; }
        public string? Memo { get; set; }
        public string? ClearStatus { get; set; }
        public bool ClearAuto { get; set; }
    }

    private class PayeeRowLite
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string? Contact { get; set; }
        public string? Notes { get; set; }
        public bool IsActive { get; set; }
        public int Cheques { get; set; }
        public string? LastDate { get; set; }
    }
}
