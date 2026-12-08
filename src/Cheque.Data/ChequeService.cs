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
               c.print_sent_at AS PrintSentAt,
               c.clear_status AS ClearStatus, c.clear_date AS ClearDate, c.clear_reason AS ClearReason,
               c.clear_note AS ClearNote, c.clear_marked_by AS ClearMarkedBy,
               c.clear_auto AS ClearAuto, c.auto_clear_off AS AutoClearOff,
               c.approved_by AS ApprovedBy, c.approved_at AS ApprovedAt,
               c.replaces_id AS ReplacesId, c.replaced_by_id AS ReplacedById,
               c.invoice_ref AS InvoiceRef, c.po_number AS PoNumber, c.memo AS Memo, c.note AS Note, c.by_hand AS ByHand, c.crossing AS Crossing,
               (SELECT COUNT(*) FROM cheque_attachment t WHERE t.cheque_id = c.id) AS AttachmentCount,
               CASE WHEN c.status = 'DRAFT' AND c.approved_at IS NULL
                         AND COALESCE((SELECT CAST(setting_value AS INTEGER) FROM app_setting WHERE setting_key = 'approval_limit_cents'), 0) > 0
                         AND c.amount_cents >= (SELECT CAST(setting_value AS INTEGER) FROM app_setting WHERE setting_key = 'approval_limit_cents')
                    THEN 1 ELSE 0 END AS NeedsApproval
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

    // Newest first. status: "DRAFT", "PRINTED", "VOID", or at the bank: "WAITING" (printed, not cleared or returned
    // yet), "CLEARED", "RETURNED"; null for all.
    // The search can also hold what the bank did: "returned abc traders" finds ABC Traders' returned cheques
    // (the words are in ChequeRules.BankStatusWord: waiting, cleared, auto, returned ...)
    public List<ChequeRow> List(string? search, string? status, int limit = 500)
    {
        var (text, bankStatus) = SplitBankWords(search);
        using var conn = _open();
        var like = "%" + text + "%";
        return conn.Query<ChequeRow>(
            SelectCheques + @"
            WHERE (@status IS NULL
                   OR (@status IN ('DRAFT','PRINTED','VOID') AND c.status = @status)
                   OR (@status = 'WAITING' AND c.status = 'PRINTED' AND c.clear_status IS NULL)
                   OR (@status = 'AUTO' AND c.clear_status = 'CLEARED' AND c.clear_auto = 1)
                   OR (@status IN ('CLEARED','RETURNED') AND c.clear_status = @status))
              AND " + BankStatusSql + @"
              AND (@like = '%%' OR IFNULL(p.name, '') LIKE @like
                   OR printf('%06d', c.cheque_number) LIKE @like
                   OR IFNULL(c.invoice_ref, '') LIKE @like OR IFNULL(c.po_number, '') LIKE @like OR IFNULL(c.memo, '') LIKE @like
                   OR IFNULL(c.note, '') LIKE @like)
            ORDER BY c.id DESC
            LIMIT @limit",
            new { status, like, limit, bankStatus }).ToList();
    }

    // All cheques of one bank account in the order they were written (oldest first), for going back and forward
    // through them on the cheque leaf (like QuickBooks' Previous and Next)
    public List<ChequeRow> ForAccount(long bankAccountId, int limit = 2000)
    {
        using var conn = _open();
        return conn.Query<ChequeRow>(
            "SELECT * FROM (" + SelectCheques + @" WHERE a.id = @bankAccountId ORDER BY c.id DESC LIMIT @limit) ORDER BY Id",
            new { bankAccountId, limit }).ToList();
    }

    // What the bank did, as a filter (null: anything)
    private const string BankStatusSql = @"(@bankStatus IS NULL
                   OR (@bankStatus = 'WAITING' AND c.status = 'PRINTED' AND c.clear_status IS NULL)
                   OR (@bankStatus = 'CLEARED' AND c.clear_status = 'CLEARED')
                   OR (@bankStatus = 'AUTO' AND c.clear_status = 'CLEARED' AND c.clear_auto = 1)
                   OR (@bankStatus = 'RETURNED' AND c.clear_status = 'RETURNED'))";

    // "returned abc" -> ("abc", "RETURNED"). Only whole words count, so a payee called "Paid Up Ltd" is still found
    // when other words are typed with it.
    public static (string Text, string? BankStatus) SplitBankWords(string? search)
    {
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        string? bank = null;
        foreach (var w in words.ToList())
        {
            var s = ChequeRules.BankStatusWord(w);
            if (s == null || bank != null) continue;
            bank = s;
            words.Remove(w);
        }
        return (string.Join(' ', words), bank);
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
              AND (@invoice IS NULL OR IFNULL(c.invoice_ref, '') LIKE @invoice OR IFNULL(c.po_number, '') LIKE @invoice
                   OR IFNULL(c.memo, '') LIKE @invoice)
              AND (@from IS NULL OR c.cheque_date >= @from)
              AND (@to IS NULL OR c.cheque_date <= @to)
              AND (@min IS NULL OR c.amount_cents >= @min)
              AND (@max IS NULL OR c.amount_cents <= @max)
              AND (@status IS NULL OR c.status = @status)
              AND (@bank IS NULL OR a.id = @bank)
              AND " + BankStatusSql + @"
              AND (@clearFrom IS NULL OR c.clear_date >= @clearFrom)
              AND (@clearTo IS NULL OR c.clear_date <= @clearTo)
              AND (@reason IS NULL OR (c.clear_status = 'RETURNED' AND c.clear_reason = @reason))
            ORDER BY c.cheque_date DESC, c.id DESC
            LIMIT @limit",
            new
            {
                payee = Like(q.Payee),
                number = Like(q.Number),
                invoice = Like(q.Invoice),
                from = Day(q.From),
                to = Day(q.To),
                min = q.MinCents,
                max = q.MaxCents,
                status = string.IsNullOrEmpty(q.Status) ? null : q.Status,
                bank = q.BankAccountId,
                bankStatus = string.IsNullOrEmpty(q.BankStatus) ? null : q.BankStatus,
                clearFrom = Day(q.ClearFrom),
                clearTo = Day(q.ClearTo),
                reason = string.IsNullOrEmpty(q.ReturnReason) ? null : q.ReturnReason,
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
                     a.bank_name AS BankName, a.account_no_last4 AS Last4, a.id AS AccountId, a.branch AS Branch,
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
                BankName = r.BankName,
                Branch = r.Branch,
                Last4 = r.Last4,
                NextNumber = next,
                Left = r.Last - next + 1
            });
        }
        return list;
    }

    // ===== Writing a cheque =====

    // The cheque number is assigned here: the next unused leaf of the book, unless the Admin typed another free
    // number of the same book (chequeNumber). The screens offer that to the Admin only; on the shared server the
    // database also refuses anyone else.
    public long CreateDraft(long bookId, long payeeId, long amountCents, DateTime date,
                            string? invoiceRef = null, string? memo = null, int? chequeNumber = null, string? crossing = null,
                            string? poNumber = null)
    {
        CheckCrossing(crossing);
        invoiceRef = AttachmentRules.CleanText(invoiceRef, AttachmentRules.MaxInvoiceLength);
        poNumber = AttachmentRules.CleanText(poNumber, AttachmentRules.MaxInvoiceLength);
        memo = AttachmentRules.CleanText(memo, AttachmentRules.MaxMemoLength);
        CheckAmount(amountCents);
        CheckDate(date);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        RoleService.Require(conn, tx, _user, Permissions.ChequeWrite, amountCents);
        var book = LoadBook(conn, tx, bookId);
        var next = NextNumber(book);
        var number = chequeNumber ?? next;
        if (number != next && NumberProblem(conn, tx, book, number, null) is { } problem)
            throw new InvalidOperationException(problem);

        var payee = conn.QuerySingleOrDefault<PayeeRow>(
            "SELECT name AS Name, is_active AS IsActive FROM payee WHERE id = @payeeId", new { payeeId }, tx)
            ?? throw new InvalidOperationException("This payee no longer exists.");
        if (!payee.IsActive)
            throw new InvalidOperationException("This payee is deactivated.");

        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var id = conn.ExecuteScalar<long>(
            @"INSERT INTO cheque (cheque_book_id, cheque_number, payee_id, amount_cents, cheque_date,
                                  status, created_by, created_at, invoice_ref, po_number, memo, crossing)
              VALUES (@bookId, @number, @payeeId, @amountCents, @day, 'DRAFT', @user, @now, @invoiceRef, @poNumber, @memo, @crossing);
              SELECT last_insert_rowid();",
            new { bookId, number, payeeId, amountCents, day, user = _user, now = Now(), invoiceRef, poNumber, memo, crossing }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_CREATED",
            $"No. {number:D6}{Dot}{payee.Name}{Dot}{Money.Currency} {Money.Format(amountCents)}" +
            $"{Dot}{book.BankName} ****{book.Last4}{Dot}dated {day}" +
            (invoiceRef == null ? "" : $"{Dot}invoice {invoiceRef}") +
            (poNumber == null ? "" : $"{Dot}P.O. number {poNumber}") +
            (crossing == null ? "" : $"{Dot}{CrossingStyles.Describe(crossing)}") +
            (number != next ? $"{Dot}number typed in (the next was {next:D6})" : ""), tx);
        AfterDraftSaved(conn, tx, id);

        tx.Commit();
        return id;
    }

    // ===== Cheques written by hand =====

    // A blank leaf from one of the books was given out, the client filled it in and sent a photo. The cheque is
    // recorded as issued (like a printed one: it waits at the bank, and can be cleared, returned or voided), with
    // its own leaf number from the book. The photo is attached afterwards with AddAttachment.
    public long RecordHandwritten(long bookId, int number, long payeeId, long amountCents, DateTime date,
                                  string? invoiceRef = null, string? memo = null)
    {
        invoiceRef = AttachmentRules.CleanText(invoiceRef, AttachmentRules.MaxInvoiceLength);
        memo = AttachmentRules.CleanText(memo, AttachmentRules.MaxMemoLength);
        CheckAmount(amountCents);
        CheckDate(date);

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        RoleService.Require(conn, tx, _user, Permissions.ChequeWrite, amountCents);

        var book = LoadBook(conn, tx, bookId);
        if (NumberProblem(conn, tx, book, number, null) is { } problem)
            throw new InvalidOperationException(problem);

        var payee = conn.QuerySingleOrDefault<PayeeRow>(
            "SELECT name AS Name, is_active AS IsActive FROM payee WHERE id = @payeeId", new { payeeId }, tx)
            ?? throw new InvalidOperationException("This payee no longer exists.");
        if (!payee.IsActive)
            throw new InvalidOperationException("This payee is deactivated.");

        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var id = conn.ExecuteScalar<long>(
            @"INSERT INTO cheque (cheque_book_id, cheque_number, payee_id, amount_cents, cheque_date,
                                  status, created_by, created_at, invoice_ref, memo, by_hand)
              VALUES (@bookId, @number, @payeeId, @amountCents, @day, 'PRINTED', @user, @now, @invoiceRef, @memo, 1);
              SELECT last_insert_rowid();",
            new { bookId, number, payeeId, amountCents, day, user = _user, now = Now(), invoiceRef, memo }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_HANDWRITTEN",
            $"No. {number:D6}{Dot}{payee.Name}{Dot}{Money.Currency} {Money.Format(amountCents)}" +
            $"{Dot}{book.BankName} ****{book.Last4}{Dot}dated {day}{Dot}written by hand on a blank leaf" +
            (invoiceRef == null ? "" : $"{Dot}invoice {invoiceRef}"), tx);
        tx.Commit();
        return id;
    }

    // ===== Choosing the cheque number (the Admin, like an invoice number in QuickBooks) =====

    /// <summary>Why this number cannot be used for a cheque in this book, or null when its leaf is free.</summary>
    public string? NumberProblem(long bookId, int number, long? exceptChequeId = null)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        return NumberProblem(conn, tx, LoadBook(conn, tx, bookId), number, exceptChequeId);
    }

    private static string? NumberProblem(IDbConnection conn, IDbTransaction tx, BookRow book, int number, long? exceptChequeId)
    {
        if (number < book.First || number > book.Last)
            return $"Cheque No. {number:D6} is not in this cheque book (No. {book.First:D6} to {book.Last:D6}). " +
                   "Check the number on the leaf, or choose the right book.";

        var status = conn.QuerySingleOrDefault<string>(
            "SELECT status FROM cheque WHERE cheque_book_id = @bookId AND cheque_number = @number AND id <> @except",
            new { bookId = book.Id, number, except = exceptChequeId ?? 0 }, tx);
        return status switch
        {
            null => null,
            "DRAFT" => $"Cheque No. {number:D6} is already used by a draft cheque. Choose another number, or delete that draft first.",
            "PRINTED" => $"Cheque No. {number:D6} was already printed. Choose another number.",
            _ => $"Cheque No. {number:D6} was voided (its leaf is spoiled). Choose another number."
        };
    }

    // The Admin gives a draft another free number of the same book, before it was sent to the printer.
    // Its old number is free again and is used for the next cheque.
    public void ChangeNumber(long chequeId, int number)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status != "DRAFT" || c.PrintSentAt != null)
            throw new InvalidOperationException("Only the number of a draft cheque that was never sent to the printer can be changed.");
        if (c.Number == number) return;

        var book = LoadBook(conn, tx, c.BookId);
        if (NumberProblem(conn, tx, book, number, chequeId) is { } problem)
            throw new InvalidOperationException(problem);

        conn.Execute("UPDATE cheque SET cheque_number = @number WHERE id = @chequeId", new { number, chequeId }, tx);
        new AuditWriter(conn).Write(_user, "CHEQUE_NUMBER_CHANGED",
            $"No. {c.NumberText}{Arrow}No. {number:D6}{Dot}{c.PayeeName}{Dot}{c.BankLabel}{Dot}No. {c.NumberText} is free again", tx);
        tx.Commit();
    }

    // ===== The crossing chosen on the leaf =====

    private static void CheckCrossing(string? crossing)
    {
        if (crossing != null && Array.IndexOf(CrossingStyles.All, crossing) < 0)
            throw new ArgumentException("Unknown crossing: " + crossing);
    }

    // Changes the crossing of a draft (null: the layout's usual crossing). The print window starts with it.
    public void SetCrossing(long chequeId, string? crossing)
    {
        CheckCrossing(crossing);
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Crossing == crossing) return;
        RoleService.Require(conn, tx, _user, Permissions.ChequeWrite, c.AmountCents);
        if (c.Status != "DRAFT" || c.PrintSentAt != null)
            throw new InvalidOperationException("Only the crossing of a draft that was never sent to the printer can be changed.");

        conn.Execute("UPDATE cheque SET crossing = @crossing WHERE id = @chequeId", new { crossing, chequeId }, tx);
        new AuditWriter(conn).Write(_user, "CHEQUE_EDITED",
            $"No. {c.NumberText}: crossing {(c.Crossing == null ? "usual" : CrossingStyles.Label(c.Crossing))}{Arrow}" +
            $"{(crossing == null ? "usual" : CrossingStyles.Label(crossing))}", tx);
        tx.Commit();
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
        RoleService.Require(conn, tx, _user, Permissions.ChequeWrite, amountCents);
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
        AfterDraftSaved(conn, tx, chequeId);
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
        conn.Execute("DELETE FROM cheque_attachment WHERE cheque_id = @chequeId", new { chequeId }, tx);
        conn.Execute("DELETE FROM planned_payment_done WHERE cheque_id = @chequeId", new { chequeId }, tx);
        conn.Execute("DELETE FROM cheque WHERE id = @chequeId", new { chequeId }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_DRAFT_DELETED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}{c.BankLabel}{Dot}dated {c.ChequeDate}{Dot}number {c.NumberText} is free again", tx);

        tx.Commit();
    }

    // ===== What the cheque pays for: invoice number, memo and attached files =====

    // The invoice or bill number and the memo can be filled in or corrected at any time, also after printing
    // (they are never printed on the cheque); a void cheque keeps what it had. Every change is in the activity log.
    public void SaveDetails(long chequeId, string? invoiceRef, string? memo)
        => SaveDetails(chequeId, invoiceRef, memo, null, updatePoNumber: false);

    public void SaveDetails(long chequeId, string? invoiceRef, string? memo, string? poNumber)
        => SaveDetails(chequeId, invoiceRef, memo, poNumber, updatePoNumber: true);

    private void SaveDetails(long chequeId, string? invoiceRef, string? memo, string? poNumber, bool updatePoNumber)
    {
        invoiceRef = AttachmentRules.CleanText(invoiceRef, AttachmentRules.MaxInvoiceLength);
        if (updatePoNumber) poNumber = AttachmentRules.CleanText(poNumber, AttachmentRules.MaxInvoiceLength);
        memo = AttachmentRules.CleanText(memo, AttachmentRules.MaxMemoLength);

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        RoleService.Require(conn, tx, _user, Permissions.ChequeFiles);
        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.InvoiceRef == invoiceRef && c.Memo == memo && (!updatePoNumber || c.PoNumber == poNumber)) return;
        if (c.Status == "VOID") throw new InvalidOperationException("A voided cheque cannot be changed.");

        if (updatePoNumber)
            conn.Execute("UPDATE cheque SET invoice_ref = @invoiceRef, po_number = @poNumber, memo = @memo WHERE id = @chequeId",
                         new { invoiceRef, poNumber, memo, chequeId }, tx);
        else
            conn.Execute("UPDATE cheque SET invoice_ref = @invoiceRef, memo = @memo WHERE id = @chequeId",
                         new { invoiceRef, memo, chequeId }, tx);
        var changes = new List<string>();
        if (c.InvoiceRef != invoiceRef) changes.Add($"invoice {c.InvoiceRef ?? "(none)"}{Arrow}{invoiceRef ?? "(none)"}");
        if (updatePoNumber && c.PoNumber != poNumber) changes.Add($"P.O. number {c.PoNumber ?? "(none)"}{Arrow}{poNumber ?? "(none)"}");
        if (c.Memo != memo) changes.Add($"memo {c.Memo ?? "(none)"}{Arrow}{memo ?? "(none)"}");
        new AuditWriter(conn).Write(_user, "CHEQUE_DETAILS_CHANGED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}: {string.Join("; ", changes)}", tx);
        tx.Commit();
    }

    // The note: for the records only (what the invoice or P.O. was about), never printed. Saved on its own,
    // so the memo that is printed on the cheque is never touched by it. Any time, also after printing.
    public const int MaxNoteLength = 1000;

    public void SaveNote(long chequeId, string? note)
    {
        note = AttachmentRules.CleanText(note, MaxNoteLength);

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        RoleService.Require(conn, tx, _user, Permissions.ChequeFiles);
        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Note == note) return;
        if (c.Status == "VOID") throw new InvalidOperationException("A voided cheque cannot be changed.");

        conn.Execute("UPDATE cheque SET note = @note WHERE id = @chequeId", new { note, chequeId }, tx);
        new AuditWriter(conn).Write(_user, "CHEQUE_DETAILS_CHANGED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}: note {c.Note ?? "(none)"}{Arrow}{note ?? "(none)"}", tx);
        tx.Commit();
    }

    // The files kept with a cheque, oldest first (without their content)
    public List<ChequeAttachment> Attachments(long chequeId)
    {
        using var conn = _open();
        return conn.Query<ChequeAttachment>(
            @"SELECT id AS Id, cheque_id AS ChequeId, file_name AS FileName, size_bytes AS SizeBytes,
                     added_by AS AddedBy, added_at AS AddedAt
              FROM cheque_attachment WHERE cheque_id = @chequeId ORDER BY id", new { chequeId }).ToList();
    }

    // The file itself, to open or save a copy
    public byte[] AttachmentContent(long attachmentId)
    {
        using var conn = _open();
        return conn.ExecuteScalar<byte[]?>("SELECT content FROM cheque_attachment WHERE id = @attachmentId", new { attachmentId })
            ?? throw new InvalidOperationException("This file is no longer attached.");
    }

    public long AddAttachment(long chequeId, string fileName, byte[] content)
        => SaveAttachments(chequeId, new[] { new ChequeAttachment { FileName = fileName, Content = content } }, Array.Empty<long>())
               .FirstOrDefault();

    public void RemoveAttachment(long attachmentId)
    {
        long chequeId;
        using (var conn = _open())
            chequeId = conn.ExecuteScalar<long?>("SELECT cheque_id FROM cheque_attachment WHERE id = @attachmentId", new { attachmentId })
                       ?? throw new InvalidOperationException("This file is no longer attached.");
        SaveAttachments(chequeId, Array.Empty<ChequeAttachment>(), new[] { attachmentId });
    }

    // Adds the new files and removes the chosen ones together (from the cheque window, when it is saved).
    // Files can be added to any cheque that is not void; they can be removed only while it is an unsent draft.
    public List<long> SaveAttachments(long chequeId, IEnumerable<ChequeAttachment> added, IEnumerable<long> removedIds)
    {
        var adds = added.ToList();
        var removes = removedIds.Distinct().ToList();
        var ids = new List<long>();
        if (adds.Count == 0 && removes.Count == 0) return ids;

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status == "VOID") throw new InvalidOperationException("Files cannot be attached to or removed from a voided cheque.");
        if (removes.Count > 0 && !c.CanEdit)
            throw new InvalidOperationException("This cheque has gone to the printer, so its files stay with it. You can still add more.");
        if (c.AttachmentCount - removes.Count + adds.Count > AttachmentRules.MaxPerCheque)
            throw new InvalidOperationException($"A cheque can have at most {AttachmentRules.MaxPerCheque} files.");

        var audit = new AuditWriter(conn);
        foreach (var id in removes)
        {
            var name = conn.ExecuteScalar<string?>(
                "SELECT file_name FROM cheque_attachment WHERE id = @id AND cheque_id = @chequeId", new { id, chequeId }, tx);
            if (name == null) continue;
            conn.Execute("DELETE FROM cheque_attachment WHERE id = @id", new { id }, tx);
            audit.Write(_user, "CHEQUE_FILE_REMOVED", $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{name}", tx);
        }
        foreach (var a in adds)
        {
            var content = a.Content ?? throw new InvalidOperationException("The file has no content.");
            var name = AttachmentRules.CleanName(a.FileName);
            var problem = AttachmentRules.Problem(name, content);
            if (problem != null) throw new InvalidOperationException(problem);
            ids.Add(conn.ExecuteScalar<long>(
                @"INSERT INTO cheque_attachment (cheque_id, file_name, size_bytes, content, added_by, added_at)
                  VALUES (@chequeId, @name, @size, @content, @user, @now);
                  SELECT last_insert_rowid();",
                new { chequeId, name, size = (long)content.Length, content, user = _user, now = Now() }, tx));
            audit.Write(_user, "CHEQUE_FILE_ADDED",
                $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{name} ({AttachmentRules.SizeText(content.Length)})", tx);
        }
        tx.Commit();
        return ids;
    }

    // ===== At the bank (Admin only) =====

    // The bank statement shows these printed cheques were paid: the money has left the account on that date.
    // The screens offer this to the Admin only; on the shared server the database also refuses anyone else.
    public int MarkCleared(IEnumerable<long> chequeIds, DateTime date, string? note)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var day = BankDay(date);
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        RoleService.Require(conn, tx, _user, Permissions.BankStatus);
        var done = 0;
        foreach (var chequeId in chequeIds.Distinct())
        {
            var c = WaitingCheque(conn, tx, chequeId, date, true);
            conn.Execute(
                @"UPDATE cheque SET clear_status = 'CLEARED', clear_date = @day, clear_reason = NULL, clear_note = @note,
                                    clear_marked_by = @user, clear_marked_at = @now, clear_auto = 0
                  WHERE id = @chequeId",
                new { day, note, user = _user, now = Now(), chequeId }, tx);
            new AuditWriter(conn).Write(_user, "CHEQUE_CLEARED",
                $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
                $"{Dot}{c.BankLabel}{Dot}cleared on {day}{(note == null ? "" : $" ({note})")}" +
                (c.IsAutoCleared ? $"{Dot}confirms the automatic clearing of {c.ClearDate}" : ""), tx);
            done++;
        }
        tx.Commit();
        return done;
    }

    // The bank sent a printed cheque back unpaid (a cheque return notice). It stays printed and can be voided,
    // and a new cheque can be written for the payee.
    public void MarkReturned(long chequeId, DateTime date, string reasonCode, string? note)
    {
        var reason = ChequeRules.FindReturnReason(reasonCode) ?? throw new InvalidOperationException("Please choose why it was returned.");
        note = CleanNote(reasonCode, note);
        var day = BankDay(date);
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        RoleService.Require(conn, tx, _user, Permissions.BankStatus);
        var c = WaitingCheque(conn, tx, chequeId, date, false);     // a post-dated cheque can come back early
        conn.Execute(
            @"UPDATE cheque SET clear_status = 'RETURNED', clear_date = @day, clear_reason = @reasonCode, clear_note = @note,
                                clear_marked_by = @user, clear_marked_at = @now, clear_auto = 0
              WHERE id = @chequeId",
            new { day, reasonCode, note, user = _user, now = Now(), chequeId }, tx);
        new AuditWriter(conn).Write(_user, "CHEQUE_RETURNED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}{c.BankLabel}{Dot}returned on {day}{Dot}reason: {reason.Text}{NoteText(note)}" +
            (c.IsAutoCleared ? $"{Dot}it had been taken as cleared automatically on {c.ClearDate}" : ""), tx);
        Notify(conn, tx, "returned|" + chequeId, $"Cheque No. {c.NumberText} was returned by the bank",
            $"{c.PayeeName}  \u00B7  {Money.Currency} {Money.Format(c.AmountCents ?? 0)}  \u00B7  {c.BankLabel}. " +
            $"Reason: {reason.Text}{NoteText(note)}. Void it and write a replacement, or contact the payee.");
        tx.Commit();
    }

    // A mark made by mistake: the cheque is waiting at the bank again. The earlier mark stays in the logs.
    public void UndoBankStatus(long chequeId)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        RoleService.Require(conn, tx, _user, Permissions.BankStatus);
        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.ClearStatus == null) throw new InvalidOperationException("This cheque is not marked cleared or returned.");
        if (c.Status != "PRINTED") throw new InvalidOperationException("This cheque was voided after it was returned, so the mark stays.");
        conn.Execute(
            @"UPDATE cheque SET clear_status = NULL, clear_date = NULL, clear_reason = NULL, clear_note = NULL,
                                clear_marked_by = NULL, clear_marked_at = NULL, clear_auto = 0,
                                auto_clear_off = CASE WHEN @wasAuto = 1 THEN 1 ELSE auto_clear_off END
              WHERE id = @chequeId", new { chequeId, wasAuto = c.IsAutoCleared ? 1 : 0 }, tx);
        Resolve(conn, tx, "returned|" + chequeId);
        new AuditWriter(conn).Write(_user, c.IsAutoCleared ? "CHEQUE_NOT_PAID_YET" : "CHEQUE_BANK_MARK_UNDONE",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}{c.BankLabel}{Dot}" +
            (c.IsAutoCleared
                ? $"was taken as cleared automatically on {c.ClearDate}; not paid yet, waiting again (it will not be cleared automatically again)"
                : $"was {(c.IsCleared ? "cleared" : "returned")} on {c.ClearDate}, now waiting again"), tx);
        tx.Commit();
    }

    // ===== Approval of large cheques (Admin only) =====

    private const string AdminUser = "admin";

    public static long ApprovalLimit(IDbConnection conn, IDbTransaction? tx)
        => conn.ExecuteScalar<long?>(
               "SELECT CAST(setting_value AS INTEGER) FROM app_setting WHERE setting_key = 'approval_limit_cents'",
               transaction: tx) ?? 0;

    // The Admin (or someone whose role allows approving) approves a large draft, so it can be printed.
    // Changing it afterwards needs a new approval. Nobody but the Admin approves a cheque they wrote themselves.
    public void Approve(long chequeId)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var approver = _user == AdminUser || RoleService.Grants(conn, tx, _user, Permissions.ChequeApprove);
        if (!approver) throw new InvalidOperationException("Only the Admin, or someone whose role allows approving, can approve a cheque.");
        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (_user != AdminUser && string.Equals(c.CreatedBy, _user, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("You wrote this cheque, so someone else must approve it.");
        if (c.Status != "DRAFT") throw new InvalidOperationException("Only a draft can be approved.");
        if (!c.NeedsApproval) throw new InvalidOperationException("This cheque does not need approval.");
        conn.Execute("UPDATE cheque SET approved_by = @user, approved_at = @now WHERE id = @chequeId",
                     new { user = _user, now = Now(), chequeId }, tx);
        Resolve(conn, tx, "approve|" + chequeId);
        new AuditWriter(conn).Write(_user, "CHEQUE_APPROVED",
            $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
            $"{Dot}{c.BankLabel}{Dot}written by {c.CreatedBy}", tx);
        tx.Commit();
    }

    // Everyone, the Admin included, needs the approval recorded first (the Admin approves with one click)
    private void CheckApproved(ChequeRow c)
    {
        if (c.NeedsApproval)
            throw new InvalidOperationException(_user == AdminUser
                ? $"Cheque No. {c.NumberText} is above the approval limit. Approve it first."
                : $"Cheque No. {c.NumberText} is above the approval limit. The Admin must approve it before it is printed.");
    }

    // Asked BEFORE anything is sent to the printer (a real cheque or a test page): a cheque that still needs
    // approval must never reach paper. Read fresh from the database, so an approval just given counts.
    public void CheckCanPrint(long chequeId)
    {
        var c = Get(chequeId) ?? throw new InvalidOperationException("This cheque no longer exists.");
        CheckApproved(c);
    }

    // After a draft is written or changed: the Admin's own large cheques count as approved; anyone else's ask the Admin
    private void AfterDraftSaved(IDbConnection conn, IDbTransaction tx, long chequeId)
    {
        var c = conn.QuerySingle<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx);
        if (!c.NeedsApproval) return;
        if (_user == AdminUser)
        {
            conn.Execute("UPDATE cheque SET approved_by = @user, approved_at = @now WHERE id = @chequeId",
                         new { user = _user, now = Now(), chequeId }, tx);
            return;
        }
        var limit = ApprovalLimit(conn, tx);
        Notify(conn, tx, "approve|" + chequeId, $"Cheque No. {c.NumberText} needs your approval",
            $"{c.PayeeName}  \u00B7  {Money.Currency} {Money.Format(c.AmountCents ?? 0)}  \u00B7  {c.BankLabel}, written by {_user}. " +
            $"Cheques of {Money.Currency} {Money.Format(limit)} or more must be approved by the Admin before printing.");
    }

    // ===== Returned cheques: void and replace =====

    // The returned cheque is voided and linked to the new cheque written for the same payee
    public void ReplaceReturned(long returnedId, long newId)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var old = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @returnedId", new { returnedId }, tx)
            ?? throw new InvalidOperationException("The returned cheque no longer exists.");
        var next = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @newId", new { newId }, tx)
            ?? throw new InvalidOperationException("The new cheque no longer exists.");
        if (old.Status != "PRINTED" || !old.IsReturned)
            throw new InvalidOperationException($"Cheque No. {old.NumberText} is not a returned cheque.");

        var note = $"Returned by the bank on {old.ClearDate}; replaced by cheque No. {next.NumberText}";
        conn.Execute(
            @"UPDATE cheque SET status = 'VOID', void_reason = 'CANCELLED', void_note = @note,
                                voided_by = @user, voided_at = @now, replaced_by_id = @newId
              WHERE id = @returnedId",
            new { note, user = _user, now = Now(), newId, returnedId }, tx);
        conn.Execute("UPDATE cheque SET replaces_id = @returnedId WHERE id = @newId", new { returnedId, newId }, tx);
        ResolveNotices(conn, tx, returnedId);
        new AuditWriter(conn).Write(_user, "CHEQUE_REPLACED",
            $"No. {old.NumberText} (returned){Arrow}No. {next.NumberText}{Dot}{old.PayeeName}{Dot}" +
            $"{Money.Currency} {Money.Format(old.AmountCents ?? 0)}{Dot}{old.BankLabel}", tx);
        tx.Commit();
    }

    // ===== Follow-up notices =====

    // ===== Cleared automatically =====

    // The working days after the cheque date when a printed cheque is taken as cleared (0: off, the default)
    public static int AutoClearDays(IDbConnection conn, IDbTransaction? tx)
    {
        var text = conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = 'auto_clear_days'", transaction: tx);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d)
            ? Math.Clamp(d, 0, ChequeRules.MaxAutoClearDays) : 0;
    }

    // Run now and then on every PC (with the payment reminders). Each cheque is cleared once only: the database takes
    // one PC's change and the others then find nothing to do. Returns how many were cleared now.
    public int AutoClear()
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var days = AutoClearDays(conn, tx);
        if (days <= 0) return 0;

        var today = DateTime.Today;
        var lookBack = today.AddDays(-(ChequeRules.AutoClearLookBackDays + days * 2 + 4)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var waiting = conn.Query<ChequeRow>(
            SelectCheques + @" WHERE c.status = 'PRINTED' AND c.clear_status IS NULL AND c.auto_clear_off = 0
                                 AND c.cheque_date >= @lookBack AND c.cheque_date <= @today",
            new { lookBack, today = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }, tx).ToList();

        var done = 0;
        var audit = new AuditWriter(conn);
        foreach (var c in waiting)
        {
            if (!DateTime.TryParseExact(c.ChequeDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            var due = ChequeRules.AutoClearDay(date, days);
            if (due > today || due < today.AddDays(-ChequeRules.AutoClearLookBackDays) || c.IsOutOfDate) continue;
            // At least the set number of calendar days (the database checks the same); working days are never fewer
            if ((today - date).TotalDays < days) continue;
            var day = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var changed = conn.Execute(
                @"UPDATE cheque SET clear_status = 'CLEARED', clear_date = @day, clear_reason = NULL,
                                    clear_note = 'Cleared automatically', clear_marked_by = 'System', clear_marked_at = @now,
                                    clear_auto = 1
                  WHERE id = @id AND status = 'PRINTED' AND clear_status IS NULL AND auto_clear_off = 0",
                new { day, now = Now(), id = c.Id }, tx);
            if (changed != 1) continue;          // another PC was first
            audit.Write(_user, "CHEQUE_AUTO_CLEARED",
                $"No. {c.NumberText}{Dot}{c.PayeeName}{Dot}{Money.Currency} {Money.Format(c.AmountCents ?? 0)}" +
                $"{Dot}{c.BankLabel}{Dot}dated {c.ChequeDate}, taken as cleared on {day} ({days} working days later)", tx);
            done++;
        }
        tx.Commit();
        return done;
    }

    // Run now and then (with the payment reminders): cheques not cleared after 5 months get a notice, and notices
    // about cheques that no longer need anything (cleared, voided, approved, printed) are marked done
    public int RefreshFollowUps()
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var waiting = conn.Query<ChequeRow>(SelectCheques + " WHERE c.status = 'PRINTED' AND c.clear_status IS NULL", transaction: tx)
                          .Where(c => c.IsStale).ToList();
        var added = 0;
        foreach (var c in waiting)
            if (Notify(conn, tx, "stale|" + c.Id,
                    c.IsOutOfDate ? $"Cheque No. {c.NumberText} is out of date and was never cleared"
                                  : $"Cheque No. {c.NumberText} has not cleared after 5 months",
                    $"{c.PayeeName}  \u00B7  {Money.Currency} {Money.Format(c.AmountCents ?? 0)}  \u00B7  {c.BankLabel}, dated {c.ChequeDate}. " +
                    (c.IsOutOfDate ? $"It went out of date on {c.OutOfDateOn:yyyy-MM-dd}: the bank will not pay it. Void it, and write a new one if the payee still needs paying."
                                   : $"It goes out of date on {c.OutOfDateOn:yyyy-MM-dd}. Check with the payee, or void it.")))
                added++;

        var open = conn.Query<(long Id, string Key)>(
            @"SELECT id, key FROM notification WHERE resolved_at IS NULL
                AND (key LIKE 'stale|%' OR key LIKE 'approve|%' OR key LIKE 'returned|%')", transaction: tx).ToList();
        foreach (var (id, key) in open)
        {
            var parts = key.Split('|');
            if (parts.Length != 2 || !long.TryParse(parts[1], out var chequeId)) continue;
            var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx);
            var stillNeeded = c != null && parts[0] switch
            {
                "stale" => c.IsStale,
                "approve" => c.NeedsApproval,
                "returned" => c.Status == "PRINTED" && c.IsReturned,
                _ => true
            };
            if (!stillNeeded)
                conn.Execute("UPDATE notification SET resolved_at = @now WHERE id = @id", new { now = Now(), id }, tx);
        }
        tx.Commit();
        return added;
    }

    // Adds a notice for everyone (once per key). A notice that was done and is needed again comes back as new.
    private static bool Notify(IDbConnection conn, IDbTransaction tx, string key, string title, string body)
    {
        static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "\u2026";
        var found = conn.Query<(long Id, string? ResolvedAt)>(
            "SELECT id, resolved_at FROM notification WHERE key = @key", new { key }, tx).ToList();
        if (found.Count > 0)
        {
            var e = found[0];
            if (e.ResolvedAt == null) return false;
            conn.Execute("UPDATE notification SET resolved_at = NULL, created_at = @now, title = @title, body = @body WHERE id = @id",
                         new { now = Now(), title = Cut(title, 200), body = Cut(body, 1000), id = e.Id }, tx);
            conn.Execute("DELETE FROM notification_read WHERE notification_id = @id", new { id = e.Id }, tx);
            return true;
        }
        conn.Execute(
            @"INSERT INTO notification (kind, key, title, body, created_at) VALUES ('SYSTEM', @key, @title, @body, @now)",
            new { key, title = Cut(title, 200), body = Cut(body, 1000), now = Now() }, tx);
        return true;
    }

    private static void Resolve(IDbConnection conn, IDbTransaction tx, string key)
        => conn.Execute("UPDATE notification SET resolved_at = @now WHERE key = @key AND resolved_at IS NULL",
                        new { now = Now(), key }, tx);

    private static void ResolveNotices(IDbConnection conn, IDbTransaction tx, long chequeId)
    {
        foreach (var kind in new[] { "returned", "stale", "approve" }) Resolve(conn, tx, $"{kind}|{chequeId}");
    }

    // ===== Bank statement =====

    // What each statement line would do: mark a cheque of this account cleared or returned, or nothing (and why)
    public List<StatementMatch> MatchStatement(long bankAccountId, IReadOnlyList<StatementLine> lines)
    {
        using var conn = _open();
        var cheques = conn.Query<ChequeRow>(SelectCheques + " WHERE a.id = @bankAccountId AND c.status IN ('PRINTED','VOID')",
                                            new { bankAccountId }).ToList();
        var byNumber = cheques.GroupBy(c => c.Number).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Status == "PRINTED").First());

        var list = new List<StatementMatch>();
        foreach (var line in lines)
        {
            var m = new StatementMatch { Line = line };
            list.Add(m);
            if (line.ChequeNumber is not int number) { m.Result = "Not a cheque"; continue; }
            if (!byNumber.TryGetValue(number, out var c)) { m.Result = "No printed cheque with this number in this account"; continue; }
            m.Cheque = c;
            if (line.AmountCents != c.AmountCents)
            {
                m.Result = $"Amount differs: cheque No. {c.NumberText} is {Money.Format(c.AmountCents ?? 0)}";
                continue;
            }
            if (c.Status == "VOID") { m.Result = $"Cheque No. {c.NumberText} is VOID: check with the bank"; continue; }

            if (line.LooksReturned)
            {
                if (c.IsReturned) m.Result = "Already marked returned";
                else if (c.IsConfirmedCleared) m.Result = "Marked cleared: undo that first if it was returned";
                else { m.Action = "RETURN"; m.Result = $"Mark returned: No. {c.NumberText} {c.PayeeName}"; }
            }
            else
            {
                if (c.IsConfirmedCleared) m.Result = $"Already cleared on {c.ClearDate}";
                else if (c.IsReturned) m.Result = "Marked returned";
                else if (string.CompareOrdinal(m.DateText, c.ChequeDate ?? "") < 0)
                    m.Result = $"Paid before the cheque date ({c.ChequeDate}): check with the bank";
                else if (c.IsAutoCleared) { m.Action = "CLEAR"; m.Result = $"Confirm cleared: No. {c.NumberText} {c.PayeeName} (was cleared automatically)"; }
                else { m.Action = "CLEAR"; m.Result = $"Mark cleared: No. {c.NumberText} {c.PayeeName}"; }
            }
        }

        // A cheque paid and then reversed in the same statement was returned: only the return counts
        foreach (var g in list.Where(m => m.Cheque != null && m.Action.Length > 0).GroupBy(m => m.Cheque!.Id))
        {
            if (g.Any(m => m.Action == "RETURN"))
                foreach (var paid in g.Where(m => m.Action == "CLEAR"))
                {
                    paid.Action = "";
                    paid.Result = "Returned later in this statement";
                }
            foreach (var extra in g.Where(m => m.Action.Length > 0).Skip(1))
            {
                extra.Action = "";
                extra.Result = "Same cheque again in this statement";
            }
        }
        foreach (var m in list) m.Include = m.CanApply;
        return list;
    }

    // Marks the chosen lines (Admin only). Returns how many were cleared and returned.
    public (int Cleared, int Returned) ApplyStatement(IEnumerable<StatementMatch> lines, string fileName)
    {
        if (_user != AdminUser)
        {
            using var check = _open();
            if (!RoleService.Grants(check, null, _user, Permissions.BankStatus))
                throw new InvalidOperationException("Only the Admin, or someone whose role allows it, can import a bank statement.");
        }
        int cleared = 0, returned = 0;
        var problems = new List<string>();
        foreach (var m in lines.Where(m => m.Include && m.CanApply && m.Cheque != null && m.Line.Date != null))
        {
            try
            {
                if (m.Action == "CLEAR") cleared += MarkCleared(new[] { m.Cheque!.Id }, m.Line.Date!.Value, "From the bank statement");
                else
                {
                    var why = m.Line.Description.Trim();
                    MarkReturned(m.Cheque!.Id, m.Line.Date!.Value, "OTHER",
                                 "From the bank statement: " + (why.Length == 0 ? "returned" : why.Length > 150 ? why[..150] : why));
                    returned++;
                }
            }
            catch (Exception ex) { problems.Add($"No. {m.Cheque!.NumberText}: {ex.Message}"); }
        }
        using (var conn = _open())
        using (var tx = conn.BeginTransaction())
        {
            new AuditWriter(conn).Write(_user, "STATEMENT_IMPORTED",
                $"{Path.GetFileName(fileName)}{Dot}{cleared} cleared{Dot}{returned} returned" +
                (problems.Count == 0 ? "" : $"{Dot}{problems.Count} not changed"), tx);
            tx.Commit();
        }
        if (problems.Count > 0)
            throw new InvalidOperationException($"{cleared} cleared and {returned} returned, but these were not changed:\n" + string.Join("\n", problems));
        return (cleared, returned);
    }

    private static string BankDay(DateTime date)
    {
        if (date.Date > DateTime.Today) throw new InvalidOperationException("The date from the bank statement cannot be in the future.");
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    // A printed cheque not yet marked. paid: its date must have come (a bank never pays a cheque before its date).
    private ChequeRow WaitingCheque(IDbConnection conn, IDbTransaction tx, long chequeId, DateTime date, bool paid)
    {
        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status != "PRINTED")
            throw new InvalidOperationException($"Cheque No. {c.NumberText} is not printed, so it cannot be cleared or returned.");
        if (c.ClearStatus != null && !c.IsAutoCleared)        // a cheque cleared automatically can still be confirmed or returned
            throw new InvalidOperationException($"Cheque No. {c.NumberText} is already marked {(c.IsCleared ? "cleared" : "returned")}. Undo that first.");
        if (paid && string.CompareOrdinal(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), c.ChequeDate ?? "") < 0)
            throw new InvalidOperationException($"Cheque No. {c.NumberText} is dated {c.ChequeDate}. The bank cannot have paid or returned it before that date.");
        return c;
    }

    // ===== Voiding =====

    public void Void(long chequeId, string reasonCode, string? note)
    {
        var reason = ChequeRules.FindVoidReason(reasonCode)
            ?? throw new InvalidOperationException("Please choose a reason.");
        note = CleanNote(reasonCode, note);

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        RoleService.Require(conn, tx, _user, Permissions.ChequeVoid);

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

        ResolveNotices(conn, tx, chequeId);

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
        RoleService.Require(conn, tx, _user, Permissions.ChequeVoid);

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
        RoleService.Require(conn, tx, _user, Permissions.ChequePrint);

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId",
                                                     new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status == "PRINTED") throw new InvalidOperationException("This cheque has already been printed.");
        if (c.Status != "DRAFT") throw new InvalidOperationException("A void cheque cannot be printed.");
        CheckApproved(c);

        conn.Execute("UPDATE cheque SET status = 'PRINTED' WHERE id = @chequeId", new { chequeId }, tx);
        Resolve(conn, tx, "approve|" + chequeId);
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
        RoleService.Require(conn, tx, _user, Permissions.ChequePrint);

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId", new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status != "DRAFT") throw new InvalidOperationException("Only a draft cheque can be printed.");
        CheckApproved(c);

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
        RoleService.Require(conn, tx, _user, Permissions.ChequePrint);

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
        RoleService.Require(conn, tx, _user, Permissions.ChequeReprint);

        var c = conn.QuerySingleOrDefault<ChequeRow>(SelectCheques + " WHERE c.id = @chequeId",
                                                     new { chequeId }, tx)
            ?? throw new InvalidOperationException("This cheque no longer exists.");
        if (c.Status == "DRAFT")
            throw new InvalidOperationException("This cheque has not been printed yet. Use Print instead of Reprint.");
        if (c.Status != "PRINTED")
            throw new InvalidOperationException("A void cheque cannot be printed.");
        if (c.ClearStatus != null)
            throw new InvalidOperationException(c.IsCleared
                ? "This cheque was cleared by the bank, so it cannot be printed again."
                : "This cheque was returned by the bank, so it cannot be printed again. Void it and write a new cheque.");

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
        public string? Branch { get; set; }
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