using System.Data;
using Cheque.Core;
using Cheque.Security;
using Dapper;

namespace Cheque.Data;

public class BankAccountService
{
    private const string AccountColumns =
        "id AS Id, bank_name AS BankName, branch AS Branch, account_name AS AccountName, " +
        "account_no_last4 AS Last4, is_active AS IsActive";

    private readonly Func<IDbConnection> _open;
    private readonly string _user;
    private readonly FieldCipher _cipher;

    public BankAccountService(Func<IDbConnection> open, string user, byte[] masterKey)
        : this(open, user, FieldCipher.FromMaster(masterKey)) { }

    // On a PC connected to the shared server: only the value key is here, never the database key
    public BankAccountService(Func<IDbConnection> open, string user, FieldCipher cipher)
    {
        _open = open;
        _user = user;
        _cipher = cipher;
    }

    // ===== Bank accounts =====

    public List<BankAccount> ListAccounts(bool includeInactive)
    {
        using var conn = _open();
        return conn.Query<BankAccount>(
            $@"SELECT {AccountColumns} FROM bank_account
               WHERE (@all = 1 OR is_active = 1)
               ORDER BY bank_name, account_name",
            new { all = includeInactive ? 1 : 0 }).ToList();
    }

    public long AddAccount(BankAccount a, string accountNumber)
    {
        ValidateAndTrim(a);
        var number = CleanNumber(accountNumber);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        if (NumberExists(conn, tx, a.BankName, number, null))
            throw new InvalidOperationException("This bank account is already in the system.");

        var last4 = number[^4..];
        var id = conn.ExecuteScalar<long>(
            @"INSERT INTO bank_account (bank_name, branch, account_name, account_no_last4, account_no_enc, is_active, created_at)
              VALUES (@BankName, @Branch, @AccountName, @last4, @enc, 1, @now);
              SELECT last_insert_rowid();",
            new { a.BankName, a.Branch, a.AccountName, last4, enc = Encrypt(number), now = Now() }, tx);

        new AuditWriter(conn).Write(_user, "BANK_ACCOUNT_ADDED", $"{a.BankName} ****{last4}", tx);
        tx.Commit();
        return id;
    }

    // newAccountNumber = null or empty keeps the stored number as it is
    public void UpdateAccount(BankAccount a, string? newAccountNumber)
    {
        ValidateAndTrim(a);

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var old = conn.QuerySingleOrDefault<BankAccount>(
            $"SELECT {AccountColumns} FROM bank_account WHERE id = @Id", new { a.Id }, tx)
            ?? throw new InvalidOperationException("This bank account no longer exists.");

        var changeNumber = !string.IsNullOrWhiteSpace(newAccountNumber);
        string? enc = null, last4 = null;

        if (changeNumber)
        {
            var number = CleanNumber(newAccountNumber!);
            if (NumberExists(conn, tx, a.BankName, number, a.Id))
                throw new InvalidOperationException("This bank account is already in the system.");
            enc = Encrypt(number);
            last4 = number[^4..];
        }

        conn.Execute(
            changeNumber
                ? @"UPDATE bank_account SET bank_name = @BankName, branch = @Branch, account_name = @AccountName,
                           account_no_last4 = @last4, account_no_enc = @enc WHERE id = @Id"
                : @"UPDATE bank_account SET bank_name = @BankName, branch = @Branch, account_name = @AccountName
                    WHERE id = @Id",
            new { a.BankName, a.Branch, a.AccountName, a.Id, last4, enc }, tx);

        var audit = new AuditWriter(conn);
        audit.Write(_user, "BANK_ACCOUNT_EDITED", $"{a.BankName} ****{last4 ?? old.Last4}", tx);
        if (changeNumber)
            audit.Write(_user, "BANK_ACCOUNT_NUMBER_CHANGED",
                        $"{a.BankName} ****{old.Last4} -> ****{last4}", tx);

        tx.Commit();
    }

    public void SetAccountActive(long id, bool active)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var acc = conn.QuerySingleOrDefault<BankAccount>(
            $"SELECT {AccountColumns} FROM bank_account WHERE id = @id", new { id }, tx)
            ?? throw new InvalidOperationException("This bank account no longer exists.");

        conn.Execute("UPDATE bank_account SET is_active = @a WHERE id = @id",
                     new { a = active ? 1 : 0, id }, tx);

        new AuditWriter(conn).Write(_user,
            active ? "BANK_ACCOUNT_REACTIVATED" : "BANK_ACCOUNT_DEACTIVATED", Label(acc), tx);
        tx.Commit();
    }

    // Shows the full account number. Every reveal is written to the activity log.
    public string RevealNumber(long id)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var acc = conn.QuerySingleOrDefault<BankAccount>(
            $"SELECT {AccountColumns} FROM bank_account WHERE id = @id", new { id }, tx)
            ?? throw new InvalidOperationException("This bank account no longer exists.");

        var enc = conn.ExecuteScalar<string?>(
            "SELECT account_no_enc FROM bank_account WHERE id = @id", new { id }, tx)
            ?? throw new InvalidOperationException("No account number is stored for this account.");

        var plain = Decrypt(enc);
        new AuditWriter(conn).Write(_user, "ACCOUNT_NUMBER_VIEWED", Label(acc), tx);
        tx.Commit();
        return plain;
    }

    // ===== Cheque books =====

    public List<ChequeBook> ListBooks(long accountId, bool includeInactive)
    {
        using var conn = _open();
        return conn.Query<ChequeBook>(
            @"SELECT b.id AS Id, b.bank_account_id AS BankAccountId,
                     b.first_number AS FirstNumber, b.last_number AS LastNumber, b.start_number AS StartNumber,
                     b.is_active AS IsActive,
                     (SELECT COUNT(*) FROM cheque c WHERE c.cheque_book_id = b.id) AS Used,
                     (SELECT MAX(c.cheque_number) FROM cheque c WHERE c.cheque_book_id = b.id) AS HighestUsed,
                     " + ChequeService.FreeNumberSql + @" AS FirstFree
              FROM cheque_book b
              WHERE b.bank_account_id = @accountId AND (@all = 1 OR b.is_active = 1)
              ORDER BY b.first_number",
            new { accountId, all = includeInactive ? 1 : 0 }).ToList();
    }

    // startAt: the first leaf this system should use, when the book's first leaves were already used
    // before it (by hand). Null or the first number = use the whole book.
    public long AddBook(long accountId, int first, int last, int? startAt = null)
    {
        CheckNumbers(first, last, startAt);
        var start = startAt is int s && s > first ? s : (int?)null;

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var acc = conn.QuerySingleOrDefault<BankAccount>(
            $"SELECT {AccountColumns} FROM bank_account WHERE id = @accountId", new { accountId }, tx)
            ?? throw new InvalidOperationException("This bank account no longer exists.");
        if (!acc.IsActive)
            throw new InvalidOperationException("This bank account is deactivated.");

        CheckOverlap(conn, tx, accountId, first, last, null);

        var id = conn.ExecuteScalar<long>(
            @"INSERT INTO cheque_book (bank_account_id, first_number, last_number, start_number, is_active, created_at)
              VALUES (@accountId, @first, @last, @start, 1, @now);
              SELECT last_insert_rowid();",
            new { accountId, first, last, start, now = Now() }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_BOOK_ADDED",
            $"{Label(acc)}: {first:D6}-{last:D6}{StartText(first, start)}", tx);
        tx.Commit();
        return id;
    }

    // Corrects a cheque book's numbers. Once cheques are written from it, the numbers can only change so that
    // every cheque written stays inside the book.
    public void UpdateBook(long bookId, int first, int last, int? startAt)
    {
        CheckNumbers(first, last, startAt);
        var start = startAt is int s && s > first ? s : (int?)null;

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var old = LoadBookInfo(conn, tx, bookId);

        var used = conn.QuerySingle<UsedRange>(
            @"SELECT COUNT(*) AS Count, MIN(cheque_number) AS Lowest, MAX(cheque_number) AS Highest
              FROM cheque WHERE cheque_book_id = @bookId", new { bookId }, tx);
        if (used.Count > 0 && (first > used.Lowest || last < used.Highest))
            throw new InvalidOperationException(
                $"Cheques {used.Lowest:D6} to {used.Highest:D6} are already written from this book, " +
                "so the book must still include those numbers.");

        CheckOverlap(conn, tx, old.AccountId, first, last, bookId);

        if (old.First == first && old.Last == last && old.Start == start) return;

        conn.Execute(
            "UPDATE cheque_book SET first_number = @first, last_number = @last, start_number = @start WHERE id = @bookId",
            new { first, last, start, bookId }, tx);

        new AuditWriter(conn).Write(_user, "CHEQUE_BOOK_EDITED",
            $"{old.BankName} ****{old.Last4}: {old.First:D6}-{old.Last:D6}{StartText(old.First, old.Start)}" +
            $" \u2192 {first:D6}-{last:D6}{StartText(first, start)}", tx);
        tx.Commit();
    }

    // Removes a cheque book added by mistake. Only possible while no cheque (draft, printed or void) uses it;
    // after that it can only be deactivated, so the record of its cheques stays complete.
    public void DeleteBook(long bookId)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var old = LoadBookInfo(conn, tx, bookId);

        var used = conn.ExecuteScalar<long>("SELECT COUNT(*) FROM cheque WHERE cheque_book_id = @bookId", new { bookId }, tx);
        if (used > 0)
            throw new InvalidOperationException(
                "Cheques have already been written from this book, so it cannot be deleted. Deactivate it instead.");

        conn.Execute("DELETE FROM cheque_book WHERE id = @bookId", new { bookId }, tx);
        new AuditWriter(conn).Write(_user, "CHEQUE_BOOK_DELETED",
            $"{old.BankName} ****{old.Last4}: {old.First:D6}-{old.Last:D6}", tx);
        tx.Commit();
    }

    private const string AdminUser = "admin";      // the Admin's sign-in name

    // Removes a bank account added by mistake. Only the Admin can do it, and only while no cheque has ever
    // been written on it: printed and void cheques are permanent records, so after that the account can only
    // be deactivated. Its empty cheque books, print layout (templates) and any planned payments on it go with
    // it; the activity log and the change history keep the trail.
    public void DeleteAccount(long id)
    {
        if (_user != AdminUser) throw new InvalidOperationException("Only the Admin can delete a bank account.");

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var label = conn.ExecuteScalar<string>(
            "SELECT bank_name || ' ****' || account_no_last4 FROM bank_account WHERE id = @id", new { id }, tx)
            ?? throw new InvalidOperationException("This bank account no longer exists.");

        var cheques = conn.ExecuteScalar<long>(
            @"SELECT COUNT(*) FROM cheque c
              JOIN cheque_book b ON b.id = c.cheque_book_id
              WHERE b.bank_account_id = @id", new { id }, tx);
        if (cheques > 0)
            throw new InvalidOperationException(
                $"This account cannot be deleted: {cheques} cheque(s) have been written on it. Printed or void cheques " +
                "are permanent records. Delete any drafts first (Cheques › More › Delete draft); then, if cheques " +
                "remain, deactivate the account instead.");

        // No cheque uses the account, so its books are empty and safe to remove along with its templates and plans.
        conn.Execute(
            @"DELETE FROM planned_payment_done WHERE planned_payment_id IN (SELECT id FROM planned_payment WHERE bank_account_id = @id);
              DELETE FROM planned_payment WHERE bank_account_id = @id;
              DELETE FROM cheque_template  WHERE bank_account_id = @id;
              DELETE FROM cheque_book      WHERE bank_account_id = @id;
              DELETE FROM bank_account     WHERE id = @id;", new { id }, tx);

        new AuditWriter(conn).Write(_user, "BANK_ACCOUNT_DELETED", label, tx);
        tx.Commit();
    }

    private static void CheckNumbers(int first, int last, int? startAt)
    {
        if (first < 1 || last < first)
            throw new InvalidOperationException("The last number must be the same as or higher than the first number.");
        if (last > 999999)
            throw new InvalidOperationException("Cheque numbers can have at most 6 digits.");
        if (last - first + 1 > 1000)
            throw new InvalidOperationException("A cheque book can have at most 1000 leaves.");
        if (startAt is int s && (s < first || s > last))
            throw new InvalidOperationException(
                $"The first leaf to use must be between {first:D6} and {last:D6}.");
    }

    private static void CheckOverlap(IDbConnection conn, IDbTransaction tx, long accountId, int first, int last, long? exceptBookId)
    {
        var overlaps = conn.ExecuteScalar<long>(
            @"SELECT COUNT(*) FROM cheque_book
              WHERE bank_account_id = @accountId AND first_number <= @last AND last_number >= @first
                AND (@exceptBookId IS NULL OR id <> @exceptBookId)",
            new { accountId, first, last, exceptBookId }, tx);
        if (overlaps > 0)
            throw new InvalidOperationException("These numbers overlap with another cheque book on this account.");
    }

    private static string StartText(int first, int? start)
        => start is int s && s > first ? $" (starting at {s:D6}, {first:D6}-{s - 1:D6} used before)" : "";

    private static BookInfo LoadBookInfo(IDbConnection conn, IDbTransaction tx, long bookId)
        => conn.QuerySingleOrDefault<BookInfo>(
               @"SELECT b.bank_account_id AS AccountId, b.first_number AS First, b.last_number AS Last,
                        b.start_number AS Start, a.bank_name AS BankName, a.account_no_last4 AS Last4
                 FROM cheque_book b JOIN bank_account a ON a.id = b.bank_account_id
                 WHERE b.id = @bookId", new { bookId }, tx)
           ?? throw new InvalidOperationException("This cheque book no longer exists.");

    public void SetBookActive(long bookId, bool active)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var info = conn.QuerySingleOrDefault<BookInfo>(
            @"SELECT b.first_number AS First, b.last_number AS Last,
                     a.bank_name AS BankName, a.account_no_last4 AS Last4
              FROM cheque_book b JOIN bank_account a ON a.id = b.bank_account_id
              WHERE b.id = @bookId", new { bookId }, tx)
            ?? throw new InvalidOperationException("This cheque book no longer exists.");

        conn.Execute("UPDATE cheque_book SET is_active = @a WHERE id = @bookId",
                     new { a = active ? 1 : 0, bookId }, tx);

        new AuditWriter(conn).Write(_user,
            active ? "CHEQUE_BOOK_REACTIVATED" : "CHEQUE_BOOK_DEACTIVATED",
            $"{info.BankName} ****{info.Last4}: {info.First:D6}-{info.Last:D6}", tx);
        tx.Commit();
    }

    // ===== Helpers =====

    private static string Now() => DateTime.UtcNow.ToString("o");

    private static string Label(BankAccount a) => $"{a.BankName} ****{a.Last4}";

    private string Encrypt(string number) => _cipher.Protect(number);
    private string Decrypt(string stored) => _cipher.Unprotect(stored);

    private static void ValidateAndTrim(BankAccount a)
    {
        a.BankName = (a.BankName ?? "").Trim();
        a.AccountName = (a.AccountName ?? "").Trim();
        a.Branch = string.IsNullOrWhiteSpace(a.Branch) ? null : a.Branch.Trim();

        if (a.BankName.Length == 0)
            throw new InvalidOperationException("Please enter the bank name.");
        if (a.AccountName.Length == 0)
            throw new InvalidOperationException("Please enter the account name (the name on the account).");
        if (a.BankName.Length > 80 || a.AccountName.Length > 120 || (a.Branch?.Length ?? 0) > 80)
            throw new InvalidOperationException("One of the names is too long.");
    }

    private static string CleanNumber(string? raw)
    {
        var s = (raw ?? "").Replace(" ", "").Replace("-", "");
        if (s.Length < 4 || s.Length > 30 || !s.All(char.IsAsciiLetterOrDigit))
            throw new InvalidOperationException(
                "Enter the account number using letters and digits only (4 to 30 characters).");
        return s;
    }

    // Numbers are stored encrypted with a random value each time, so duplicates are found
    // by comparing the few accounts at the same bank that end with the same 4 digits.
    private bool NumberExists(IDbConnection conn, IDbTransaction tx, string bankName, string number, long? exceptId)
    {
        var rows = conn.Query<EncRow>(
            @"SELECT id AS Id, account_no_enc AS Enc FROM bank_account
              WHERE bank_name = @bankName COLLATE NOCASE
                AND account_no_last4 = @last4 AND account_no_enc IS NOT NULL",
            new { bankName, last4 = number[^4..] }, tx);

        return rows.Any(r => r.Id != exceptId && Decrypt(r.Enc) == number);
    }

    private class EncRow
    {
        public long Id { get; set; }
        public string Enc { get; set; } = "";
    }

    private class UsedRange
    {
        public int Count { get; set; }
        public int? Lowest { get; set; }
        public int? Highest { get; set; }
    }

    private class BookInfo
    {
        public long AccountId { get; set; }
        public int? Start { get; set; }
        public int First { get; set; }
        public int Last { get; set; }
        public string BankName { get; set; } = "";
        public string? Last4 { get; set; }
    }
}