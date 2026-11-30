using System.Data;
using Cheque.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

public class ChequeRulesTests
{
    private const string Now = "2026-11-19T00:00:00.0000000Z";

    // A fresh encrypted database with one bank account and one book (101-150)
    private static (IDbConnection Conn, long Book) NewDb()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var conn = new DbConnectionFactory(path).Open(new string('a', 64));
        Migrator.Run(conn);

        var account = conn.ExecuteScalar<long>(
            @"INSERT INTO bank_account (bank_name, account_name, created_at)
              VALUES ('Test Bank', 'Test Co', @Now); SELECT last_insert_rowid();", new { Now });
        var book = conn.ExecuteScalar<long>(
            @"INSERT INTO cheque_book (bank_account_id, first_number, last_number, created_at)
              VALUES (@account, 101, 150, @Now); SELECT last_insert_rowid();", new { account, Now });
        return (conn, book);
    }

    private static long NewPayee(IDbConnection c) => c.ExecuteScalar<long>(
        @"INSERT INTO payee (name, created_at, updated_at) VALUES ('ABC Traders', @Now, @Now);
          SELECT last_insert_rowid();", new { Now });

    private static long Draft(IDbConnection c, long book, int number) => c.ExecuteScalar<long>(
        @"INSERT INTO cheque (cheque_book_id, cheque_number, created_by, created_at)
          VALUES (@book, @number, 'accountant', @Now); SELECT last_insert_rowid();",
        new { book, number, Now });

    [Fact]
    public void Same_cheque_number_twice_in_one_book_is_rejected()
    {
        var (c, book) = NewDb();
        Draft(c, book, 101);
        Assert.Throws<SqliteException>(() => Draft(c, book, 101));
    }

    [Fact]
    public void Cheque_in_a_book_that_does_not_exist_is_rejected()
    {
        var (c, _) = NewDb();
        Assert.Throws<SqliteException>(() => Draft(c, 9999, 101));
    }

    [Fact]
    public void Void_without_a_reason_is_rejected()
    {
        var (c, book) = NewDb();
        var id = Draft(c, book, 101);
        Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE cheque SET status = 'VOID' WHERE id = @id", new { id }));
    }

    [Fact]
    public void Printed_cheque_must_have_payee_amount_and_date()
    {
        var (c, book) = NewDb();
        var id = Draft(c, book, 101);
        Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE cheque SET status = 'PRINTED' WHERE id = @id", new { id }));
    }

    [Fact]
    public void Only_a_draft_never_sent_to_the_printer_can_be_deleted()
    {
        var (c, book) = NewDb();
        var sent = Draft(c, book, 101);
        c.Execute("UPDATE cheque SET print_sent_at = @Now WHERE id = @sent", new { sent, Now });
        Assert.Throws<SqliteException>(() => c.Execute("DELETE FROM cheque WHERE id = @sent", new { sent }));

        var draft = Draft(c, book, 102);
        c.Execute("DELETE FROM cheque WHERE id = @draft", new { draft });
        Assert.Equal(0L, c.ExecuteScalar<long>("SELECT COUNT(*) FROM cheque WHERE id = @draft", new { draft }));
    }

    [Fact]
    public void Printed_cheque_cannot_change_amount_or_go_back_to_draft_but_can_be_voided()
    {
        var (c, book) = NewDb();
        var payee = NewPayee(c);
        var id = Draft(c, book, 101);
        c.Execute(@"UPDATE cheque SET payee_id = @payee, amount_cents = 125050,
                    cheque_date = '2026-11-19', status = 'PRINTED' WHERE id = @id", new { payee, id });

        Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE cheque SET amount_cents = 999999 WHERE id = @id", new { id }));
        Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE cheque SET status = 'DRAFT' WHERE id = @id", new { id }));

        c.Execute(@"UPDATE cheque SET status = 'VOID', void_reason = 'WRONG_AMOUNT',
                    voided_by = 'accountant', voided_at = @Now WHERE id = @id", new { Now, id });
        Assert.Equal("VOID", c.ExecuteScalar<string>("SELECT status FROM cheque WHERE id = @id", new { id }));
    }

    [Fact]
    public void Voided_cheque_cannot_be_changed_or_reopened()
    {
        var (c, book) = NewDb();
        var id = Draft(c, book, 101);
        c.Execute(@"UPDATE cheque SET status = 'VOID', void_reason = 'MISPRINT',
                    voided_by = 'accountant', voided_at = @Now WHERE id = @id", new { Now, id });

        Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE cheque SET status = 'DRAFT' WHERE id = @id", new { id }));
        Assert.Throws<SqliteException>(() =>
            c.Execute("UPDATE cheque SET void_reason = 'OTHER' WHERE id = @id", new { id }));
    }

    [Fact]
    public void Print_history_cannot_be_edited_or_deleted()
    {
        var (c, book) = NewDb();
        var id = Draft(c, book, 101);
        c.Execute(@"INSERT INTO cheque_print (cheque_id, kind, printed_at, printed_by, pc_name)
                    VALUES (@id, 'REAL', @Now, 'accountant', 'PC1')", new { id, Now });

        Assert.Throws<SqliteException>(() => c.Execute("UPDATE cheque_print SET kind = 'TEST'"));
        Assert.Throws<SqliteException>(() => c.Execute("DELETE FROM cheque_print"));
    }
}