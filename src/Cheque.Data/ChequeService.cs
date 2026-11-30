using System.Data;
using System.Globalization;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

public class ChequeService
{
    private const string Dot = " \u00B7 ";
    private const string Arrow = " \u2192 ";

    private const string SelectCheques = @"
        SELECT c.id AS Id, c.cheque_book_id AS BookId, c.cheque_number AS Number,
               c.payee_id AS PayeeId, p.name AS PayeeName, c.amount_cents AS AmountCents,
               c.cheque_date AS ChequeDate, c.status AS Status,
               c.void_reason AS VoidReason, c.void_note AS VoidNote,
               c.voided_by AS VoidedBy, c.voided_at AS VoidedAt,
               c.created_by AS CreatedBy, c.created_at AS CreatedAt,
               a.bank_name AS BankName, a.account_no_last4 AS Last4, a.id AS BankAccountId,
               c.print_sent_at AS PrintSentAt
        FROM cheque c
        JOIN cheque_book b ON b.id = c.cheque_book_id
        JOIN bank_account a ON a.id = b.bank_account_id
        LEFT JOIN payee p ON p.id = c.payee_id";

    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    public ChequeService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    // ===== Reading =====

    // Newest first. status: "DRAFT", "PRINTED", "VOID" or null for all.
    public List<ChequeRow> List(string? search, string? status, int limit = 500)
    {
        using var conn = _open();
        var like = "%" + (search ?? "").Trim() + "%";
        return conn.Query<ChequeRow>(
            SelectCheques + @"
            WHERE (@status IS NULL OR c.status = @status)
              AND (@like = '%%' OR IFNULL(p.name, '') LIKE @like
                   OR printf('%06d', c.cheque_number) LIKE @like)
            ORDER BY c.id DESC
            LIMIT @limit",
            new { status, like, limit }).ToList();
    }

    // Find (like QuickBooks): payee, number, date range, amount range, status and account. Newest date first.
    public List<ChequeRow> Find(ChequeQuery q)
    {
        static string? Like(string? s) => string.IsNullOrWhiteSpace(s) ? null : "%" + s.Trim() + "%";
        static string? Day(DateTime? d) => d?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        using var conn = _open();
        return conn.Query<ChequeRow>(
            SelectCheques + @"
            WHERE (@payee IS NULL OR IFNULL(p.name, '') LIKE @payee)
              AND (@number IS NULL OR printf('%06d', c.cheque_number) LIKE @number)
              AND (@from IS NULL OR c.cheque_date >= @from)
              AND (@to IS NULL OR c.cheque_date <= @to)
              AND (@min IS NULL OR c.amount_cents >= @min)
              AND (@max IS NULL OR c.amount_cents <= @max)
              AND (@status IS NULL OR c.status = @status)
              AND (@bank IS NULL OR a.id = @bank)
            ORDER BY c.cheque_date DESC, c.id DESC
            LIMIT @limit",
            new
            {
                payee = Like(q.Payee),
                number = Like(q.Number),
                from = Day(q.From),
                to = Day(q.To),
                min = q.MinCents,
                max = q.MaxCents,
                status = string.IsNullOrEmpty(q.Status) ? null : q.Status,
                bank = q.BankAccountId,
                limit = q.Limit
            }).ToList();
    }

    public ChequeRow? Get(long id)
    {
        using var conn = _open();
        return conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @id", new { id });
    }

    // Active books on active accounts that still have unused numbers
    public List<BookChoice> OpenBooks()
    {
        using var conn = _open();
        var rows = conn.Query<BookRow>(
            @"SELECT b.id AS Id, b.first_number AS First, b.last_number AS Last, b.start_number AS Start,
                     b.is_active AS BookActive, a.is_active AS AccountActive,
                     a.bank_name AS BankName, a.account_no_last4 AS Last4, a.id AS AccountId,
                     (SELECT MAX(cheque_number) FROM cheque WHERE cheque_book_id = b.id) AS Highest,
                     " + FreeNumberSql + @" AS Free
              FROM cheque_book b JOIN bank_account a ON a.id = b.bank_account_id
              WHERE b.is_active = 1 AND a.is_active = 1
              ORDER BY a.bank_name, b.first_number");

        var list = new List<BookChoice>();
        foreach (var r in rows)
        {
            var next = Next(r);
            if (next > r.Last) continue;
            list.Add(new BookChoice
            {
                BookId = r.Id,
                BankAccountId = r.AccountId,
                AccountText = $"{r.BankName} \u2022\u2022\u2022\u2022 {r.Last4}",
                NextNumber = next,
                Left = r.Last - next + 1
            });
        }
        return list;
    }

    // ===== Writing a cheque =====

    // The cheque number is assigned here: always the next unused leaf of the book
    public long CreateDraft(long bookId, long payeeId, long amountCents, DateTime date)
    {
        CheckAmount(amountCents);
        CheckDate(date);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var book = LoadBook(conn, tx, bookId);
        var number = NextNumber(book);

        var payee = conn.QuerySingleOrDefault<PayeeRow>(
            "SELECT name AS Name, is_active AS IsActive FROM payee WHERE id = @payeeId", new { payeeId }, tx)
            ?? throw new InvalidOperationException("This payee no longer exists.");
        if (!payee.IsActive)
            throw new InvalidOperationException("This payee is deactivated.");

        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var id = conn.ExecuteScalar<long>(
            @"INSERT INTO cheque (cheque_book_id, cheque_number, payee_id, amount_cents, cheque_date,
                                  status, created_by, created_at)
              VALUES (@bookId, @number, @payeeId, @amountCents, @day, 'DRAFT', @user, @now);
              SELECT last_insert_rowid();",
            new { bookId, number, payeeId, amountCents, day, user = _user, now = Now() }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_CREATED",
            $"No. {number:D6}{Dot}{payee.Name}{Dot}{Money.Currency} {Money.Format(amountCents)}" +
            $"{Dot}{book.BankName} ****{book.Last4}{Dot}dated {day}", tx);

        tx.Commit();
        return id;
    }

    // Only a draft can be edited. A printed cheque can only be voided.
    public void UpdateDraft(long chequeId, long payeeId, long amountCents, DateTime date)
    {
        CheckAmount(amountCents);
        CheckDate(date);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var old = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId",
                                                       new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (old.Status != "DRAFT")
            throw new InvalidOperationException("Only a draft cheque can be edited. Void this cheque and write a new one.");
        if (old.PrintSentAt != null)
            throw new InvalidOperationException("This cheque was already sent to the printer, so it can no longer be changed. " +
                                                "Print it again, or void it and write a new one.");

        var payee = conn.QuerySingleOrDefault<PayeeRow>(
            "SELECT name AS Name, is_active AS IsActive FROM payee WHERE id = @payeeId", new { payeeId }, tx)
            ?? throw new InvalidOperationException("This payee no longer exists.");
        if (!payee.IsActive && old.PayeeId != payeeId)
            throw new InvalidOperationException("This payee is deactivated.");

        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var changes = new List<string>();
        if (old.PayeeId != payeeId) changes.Add($"payee {old.PayeeName}{Arrow}{payee.Name}");
        if (old.AmountCents != amountCents)
            changes.Add($"amount {Money.Format(old.AmountCents ?? 0)}{Arrow}{Money.Format(amountCents)}");
        if (old.ChequeDate != day) changes.Add($"date {old.ChequeDate}{Arrow}{day}");

        if (changes.Count == 0) return;     // nothing changed, nothing to log

        conn.Execute(
            "UPDATE cheque SET payee_id = @payeeId, amount_cents = @amountCents, cheque_date = @day WHERE id = @chequeId",
            new { payeeId, amountCents, day, chequeId }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_EDITED",
            $"No. {old.NumberText}: {string.Join("; ", changes)}", tx);
        tx.Commit();
    }

    // ===== Deleting a draft (Admin only) =====

    // Removes a draft that was never sent to the printer, so its number (and its cheque leaf) is used for the next
    // cheque. Its test prints on plain paper go with it, and a planned payment it was written for is due again.
    // A draft that was sent to the printer, a printed or a void cheque can never be deleted: void it instead.
    // The screens offer this to the Admin only; on the shared server the database also refuses anyone else.
    public void DeleteDraft(long chequeId)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status != "DRAFT" || c.PrintSentAt != null)
            throw new InvalidOperationException("Only a draft that was never sent to the printer can be deleted. Void it instead.");

        conn.Execute("DELETE FROM cheque_print WHERE cheque_id = @chequeId AND kind = 'TEST'", new { chequeId }, tx);
        conn.Execute("DELETE FROM planned_payment_done WHERE cheque_id = @chequeId", new { chequeId }, tx);
        conn.Execute("DELETE FROM cheque WHERE id = @chequeId", new { chequeId }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_DRAFT_DELETED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}{c.BankLabel}{Dot}dated {c.ChequeDate}{Dot}number {c.NumberText} is free again", tx);

        tx.Commit();
    }

    // ===== Voiding =====

    public void Void(long chequeId, string reasonCode, string? note)
    {
        var reason = ChequeRules.FindVoidReason(reasonCode)
            ?? throw new InvalidOperationException("Please choose a reason.");
        note = CleanNote(reasonCode, note);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var old = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId",
                                                       new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (old.Status == "VOID")
            throw new InvalidOperationException("This cheque is already void.");

        conn.Execute(
            @"UPDATE cheque SET status = 'VOID', void_reason = @reasonCode, void_note = @note,
                                voided_by = @user, voided_at = @now
              WHERE id = @chequeId",
            new { reasonCode, note, user = _user, now = Now(), chequeId }, tx);

        // Voiding a cheque that was already printed is the risky case, so it gets its own action name
        var action = old.Status == "PRINTED" ? "CHEQUE_VOIDED" : "CHEQUE_DRAFT_VOIDED";
        new AuditWriter(conn).Write(_user, action,
            $"No. {old.NumberText}{Dot}{old.PayeeName}{Dot}{Money.Currency} {Money.Format(old.AmountCents ?? 0)}" +
            $"{Dot}{old.BankLabel}{Dot}reason: {reason.Text}{NoteText(note)}", tx);

        tx.Commit();
    }

    // A torn or spoiled blank leaf: the next number is recorded as void, so the book has no gaps
    public void SpoilNextLeaf(long bookId, string reasonCode, string? note)
    {
        var reason = ChequeRules.FindVoidReason(reasonCode)
            ?? throw new InvalidOperationException("Please choose a reason.");
        note = CleanNote(reasonCode, note);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var book = LoadBook(conn, tx, bookId);
        var number = NextNumber(book);
        var now = Now();

        conn.Execute(
            @"INSERT INTO cheque (cheque_book_id, cheque_number, status, void_reason, void_note,
                                  voided_by, voided_at, created_by, created_at)
              VALUES (@bookId, @number, 'VOID', @reasonCode, @note, @user, @now, @user, @now)",
            new { bookId, number, reasonCode, note, user = _user, now }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_LEAF_SPOILED",
            $"No. {number:D6}{Dot}{book.BankName} ****{book.Last4}{Dot}reason: {reason.Text}{NoteText(note)}", tx);

        tx.Commit();
    }

    // ===== Printing =====

    // The paper cheque came out right. Only now does the cheque become Printed (and frozen).
    public void MarkPrinted(long chequeId, string? printerName, long? templateId, PrintOptions? options = null)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId",
                                                     new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status == "PRINTED") throw new InvalidOperationException("This cheque has already been printed.");
        if (c.Status != "DRAFT") throw new InvalidOperationException("A void cheque cannot be printed.");

        conn.Execute("UPDATE cheque SET status = 'PRINTED' WHERE id = @chequeId", new { chequeId }, tx);
        InsertPrint(conn, tx, chequeId, "REAL", printerName, templateId, options);

        var crossingNote = options == null
            ? ""
            : $"{Dot}{CrossingStyles.Describe(options.Crossing)}{(options.CancelBearer ? ", or Bearer cancelled" : "")}" +
              (options.WordsLanguage == WordsLanguages.English ? "" : $"{Dot}words in {options.WordsLanguage}");

        new AuditWriter(conn).Write(_user, "CHEQUE_PRINTED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}{c.BankLabel}{Dot}dated {c.ChequeDate}{Dot}printer: {printerName ?? "unknown"}{crossingNote}", tx);

        // Payment advice to the payee, when the Admin turned it on and the payee has an email address
        try { EmailService.OnPrinted(conn, tx, c); }
        catch { /* email is extra: the print is recorded either way */ }

        tx.Commit();
    }

    // A real print of a draft was sent to the printer. Recorded at once, before anyone says whether it came out
    // right, so a cheque that may be on paper always leaves a trace, even if the program is closed or stops.
    // From now on the draft cannot be edited: it can only be printed (again) or voided.
    public void LogPrintSent(long chequeId, string? printerName, long? templateId, PrintOptions? options = null)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status != "DRAFT") throw new InvalidOperationException("Only a draft cheque can be printed.");

        conn.Execute("UPDATE cheque SET print_sent_at = COALESCE(print_sent_at, @now) WHERE id = @chequeId",
                     new { now = Now(), chequeId }, tx);
        new AuditWriter(conn).Write(_user, "CHEQUE_PRINT_SENT",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}{c.BankLabel}{Dot}dated {c.ChequeDate}{Dot}printer: {printerName ?? "unknown"}", tx);
        tx.Commit();
    }

    // A plain-paper test print of a draft: recorded, but the cheque stays a draft
    public void LogTestPrint(long chequeId, string? printerName, long? templateId)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId",
                                                     new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status != "DRAFT")
            throw new InvalidOperationException("Only a draft cheque can be test-printed.");

        InsertPrint(conn, tx, chequeId, "TEST", printerName, templateId);

        new AuditWriter(conn).Write(_user, "CHEQUE_TEST_PRINTED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}printer: {printerName ?? "unknown"}", tx);

        tx.Commit();
    }

    // A printed cheque sent to the printer again on the same leaf (a paper jam, a blank or faint print).
    // Recorded as soon as it is sent, because the leaf may now be a good cheque, and highlighted for the Admin.
    public void LogReprint(long chequeId, string? printerName, long? templateId, PrintOptions? options, string? reason)
    {
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason == null)
            throw new InvalidOperationException("Please say why this cheque is being printed again.");
        if (reason.Length > 200)
            throw new InvalidOperationException("The reason is too long (200 characters at most).");

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId",
                                                     new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status == "DRAFT")
            throw new InvalidOperationException("This cheque has not been printed yet. Use Print instead of Reprint.");
        if (c.Status != "PRINTED")
            throw new InvalidOperationException("A void cheque cannot be printed.");

        var earlier = conn.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM cheque_print WHERE cheque_id = @chequeId AND kind = 'REAL' AND reprint_reason IS NOT NULL",
            new { chequeId }, tx);

        InsertPrint(conn, tx, chequeId, "REAL", printerName, templateId, options, reason);

        new AuditWriter(conn).Write(_user, "CHEQUE_REPRINTED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}{c.BankLabel}{Dot}reason: {reason}{Dot}printer: {printerName ?? "unknown"}" +
            (earlier > 0 ? $"{Dot}reprint no. {earlier + 1}" : ""), tx);

        tx.Commit();
    }

    // How the cheque was last printed for real, so a reprint comes out the same. Null when it was not recorded.
    public PrintOptions? LastPrintOptions(long chequeId)
    {
        using var conn = _open();
        var row = conn.QuerySingleOrDefault<OptionsRow>(
            @"SELECT crossing AS Crossing, bearer_cancelled AS BearerCancelled, words_language AS WordsLanguage
              FROM cheque_print
              WHERE cheque_id = @chequeId AND kind = 'REAL'
              ORDER BY id DESC LIMIT 1", new { chequeId });
        if (row?.Crossing == null) return null;

        return new PrintOptions
        {
            Crossing = row.Crossing,
            CancelBearer = row.BearerCancelled == 1,
            WordsLanguage = row.WordsLanguage ?? WordsLanguages.English
        };
    }

    private void InsertPrint(IDbConnection conn, IDbTransaction tx, long chequeId, string kind,
                            string? printer, long? templateId, PrintOptions? options = null,
                            string? reprintReason = null)
    {
        conn.Execute(
            @"INSERT INTO cheque_print (cheque_id, kind, printed_at, printed_by, pc_name, printer_name, template_id,
                                        crossing, bearer_cancelled, words_language, reprint_reason)
              VALUES (@chequeId, @kind, @now, @user, @pc, @printer, @templateId, @crossing, @bearerCancelled,
                      @wordsLanguage, @reprintReason)",
            new
            {
                chequeId,
                kind,
                now = Now(),
                user = _user,
                pc = Environment.MachineName,
                printer,
                templateId,
                crossing = options?.Crossing,
                bearerCancelled = options == null ? (int?)null : (options.CancelBearer ? 1 : 0),
                wordsLanguage = options?.WordsLanguage,
                reprintReason
            }, tx);
    }

    // ===== Helpers =====

    private static string Now() => DateTime.UtcNow.ToString("o");

    private static string NoteText(string? note) => note == null ? "" : $" ({note})";

    private static string? CleanNote(string reasonCode, string? note)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (reasonCode == "OTHER" && note == null)
            throw new InvalidOperationException("Please describe the reason in the note.");
        if (note != null && note.Length > 200)
            throw new InvalidOperationException("The note is too long (200 characters at most).");
        return note;
    }

    private static void CheckAmount(long cents)
    {
        if (cents <= 0)
            throw new InvalidOperationException("Enter an amount greater than zero.");
        if (cents > 100_000_000_000L)
            throw new InvalidOperationException("The amount is too large.");
    }

    private static void CheckDate(DateTime date)
    {
        var today = DateTime.Today;
        if (date.Date < today.AddDays(-180))
            throw new InvalidOperationException("This date is more than 6 months old, so a bank would refuse the cheque.");
        if (date.Date > today.AddYears(1))
            throw new InvalidOperationException("This date is more than a year ahead.");
    }

    private static BookRow LoadBook(IDbConnection conn, IDbTransaction tx, long bookId)
    {
        var book = conn.QuerySingleOrDefault<BookRow>(
            @"SELECT b.id AS Id, b.first_number AS First, b.last_number AS Last, b.start_number AS Start,
                     b.is_active AS BookActive, a.is_active AS AccountActive,
                     a.bank_name AS BankName, a.account_no_last4 AS Last4,
                     (SELECT MAX(cheque_number) FROM cheque WHERE cheque_book_id = b.id) AS Highest,
                     " + FreeNumberSql + @" AS Free
              FROM cheque_book b JOIN bank_account a ON a.id = b.bank_account_id
              WHERE b.id = @bookId", new { bookId }, tx)
            ?? throw new InvalidOperationException("This cheque book no longer exists.");

        if (!book.AccountActive) throw new InvalidOperationException("This bank account is deactivated.");
        if (!book.BookActive) throw new InvalidOperationException("This cheque book is deactivated.");
        return book;
    }

    // The lowest leaf not used yet, never before the book's starting leaf (leaves used before this system are skipped).
    // Normally that is the leaf after the highest one used; after the Admin deleted a draft, its number comes first.
    private static int Next(BookRow book) => book.Free ?? Math.Max((book.Highest ?? book.First - 1) + 1, book.Start ?? book.First);

    // SQL for the lowest unused number of cheque book "b" (at or after its starting leaf)
    internal const string FreeNumberSql = @"
        CASE WHEN NOT EXISTS (SELECT 1 FROM cheque f WHERE f.cheque_book_id = b.id
                                AND f.cheque_number = COALESCE(b.start_number, b.first_number))
             THEN COALESCE(b.start_number, b.first_number)
             ELSE (SELECT MIN(f.cheque_number) + 1 FROM cheque f
                   WHERE f.cheque_book_id = b.id
                     AND f.cheque_number >= COALESCE(b.start_number, b.first_number)
                     AND NOT EXISTS (SELECT 1 FROM cheque g WHERE g.cheque_book_id = b.id
                                       AND g.cheque_number = f.cheque_number + 1))
        END";

    private static int NextNumber(BookRow book)
    {
        var next = Next(book);
        if (next > book.Last)
            throw new InvalidOperationException("This cheque book has no leaves left.");
        return next;
    }

    private class BookRow
    {
        public long Id { get; set; }
        public int First { get; set; }
        public int Last { get; set; }
        public bool BookActive { get; set; }
        public bool AccountActive { get; set; }
        public string BankName { get; set; } = "";
        public string? Last4 { get; set; }
        public int? Highest { get; set; }
        public int? Free { get; set; }
        public int? Start { get; set; }
        public long AccountId { get; set; }
    }

    private class OptionsRow
    {
        public string? Crossing { get; set; }
        public long? BearerCancelled { get; set; }
        public string? WordsLanguage { get; set; }
    }

    private class PayeeRow
    {
        public string Name { get; set; } = "";
        public bool IsActive { get; set; }
    }
}