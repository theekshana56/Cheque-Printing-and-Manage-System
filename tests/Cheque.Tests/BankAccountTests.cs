using System.Data;
using System.Security.Cryptography;
using Cheque.Core;
using Cheque.Data;
using Cheque.Security;
using Dapper;
using Xunit;

public class FieldCryptoTests
{
    private static readonly byte[] Key = Enumerable.Repeat((byte)7, 32).ToArray();

    [Fact]
    public void Protected_value_can_be_read_back()
    {
        var stored = FieldCrypto.Protect("1234567890", Key);
        Assert.DoesNotContain("1234567890", stored);
        Assert.Equal("1234567890", FieldCrypto.Unprotect(stored, Key));
    }

    [Fact]
    public void Wrong_key_cannot_read_the_value()
    {
        var stored = FieldCrypto.Protect("1234567890", Key);
        var other = Enumerable.Repeat((byte)9, 32).ToArray();
        Assert.ThrowsAny<CryptographicException>(() => FieldCrypto.Unprotect(stored, other));
    }

    [Fact]
    public void Same_value_is_stored_differently_each_time()
    {
        Assert.NotEqual(FieldCrypto.Protect("1234567890", Key), FieldCrypto.Protect("1234567890", Key));
    }
}

public class BankAccountServiceTests
{
    private static (BankAccountService Svc, Func<IDbConnection> Open) New()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var keyHex = new string('a', 64);
        var factory = new DbConnectionFactory(path);
        using (var c = factory.Open(keyHex)) Migrator.Run(c);

        Func<IDbConnection> open = () => factory.Open(keyHex);
        return (new BankAccountService(open, "accountant", Convert.FromHexString(keyHex)), open);
    }

    private static BankAccount Acc(string bank = "Commercial Bank") =>
        new() { BankName = bank, AccountName = "ABC Pvt Ltd" };

    [Fact]
    public void Account_number_is_stored_encrypted_and_can_be_revealed()
    {
        var (svc, open) = New();
        var id = svc.AddAccount(Acc(), "1234567890");

        using (var c = open())
        {
            var enc = c.ExecuteScalar<string>("SELECT account_no_enc FROM bank_account WHERE id = @id", new { id });
            Assert.DoesNotContain("1234567890", enc);
        }

        var shown = svc.ListAccounts(false).Single();
        Assert.Equal("7890", shown.Last4);
        Assert.Equal("1234567890", svc.RevealNumber(id));
    }

    [Fact]
    public void Same_account_cannot_be_added_twice_however_it_is_typed()
    {
        var (svc, _) = New();
        svc.AddAccount(Acc(), "1234 5678 90");
        Assert.Throws<InvalidOperationException>(() => svc.AddAccount(Acc("commercial bank"), "1234567890"));

        // the same number at a different bank is a different account
        svc.AddAccount(Acc("Sampath Bank"), "1234567890");
    }

    [Fact]
    public void Bad_account_numbers_are_rejected()
    {
        var (svc, _) = New();
        Assert.Throws<InvalidOperationException>(() => svc.AddAccount(Acc(), "12"));
        Assert.Throws<InvalidOperationException>(() => svc.AddAccount(Acc(), "12#4567"));
        Assert.Throws<InvalidOperationException>(() => svc.AddAccount(new BankAccount { BankName = "", AccountName = "X" }, "1234567890"));
    }

    [Fact]
    public void Cheque_books_cannot_overlap_or_have_impossible_ranges()
    {
        var (svc, _) = New();
        var acc = svc.AddAccount(Acc(), "1234567890");

        svc.AddBook(acc, 101, 150);
        Assert.Throws<InvalidOperationException>(() => svc.AddBook(acc, 150, 200));   // shares number 150
        Assert.Throws<InvalidOperationException>(() => svc.AddBook(acc, 90, 110));
        Assert.Throws<InvalidOperationException>(() => svc.AddBook(acc, 300, 200));   // last before first
        Assert.Throws<InvalidOperationException>(() => svc.AddBook(acc, 1, 5000));    // too many leaves

        svc.AddBook(acc, 151, 200);                                                   // next book is fine
        Assert.Equal(2, svc.ListBooks(acc, false).Count);
    }

    [Fact]
    public void Next_cheque_number_follows_the_numbers_already_used()
    {
        var (svc, open) = New();
        var acc = svc.AddAccount(Acc(), "1234567890");
        var book = svc.AddBook(acc, 101, 103);

        Assert.Equal("000101", svc.ListBooks(acc, false).Single().NextText);

        using (var c = open())
            foreach (var n in new[] { 101, 102 })
                c.Execute(@"INSERT INTO cheque (cheque_book_id, cheque_number, created_by, created_at)
                            VALUES (@book, @n, 'accountant', '2026-11-19T00:00:00Z')", new { book, n });

        var b = svc.ListBooks(acc, false).Single();
        Assert.Equal("000103", b.NextText);
        Assert.Equal(1, b.Left);

        using (var c = open())
            c.Execute(@"INSERT INTO cheque (cheque_book_id, cheque_number, created_by, created_at)
                        VALUES (@book, 103, 'accountant', '2026-11-19T00:00:00Z')", new { book });

        Assert.Equal("Finished", svc.ListBooks(acc, false).Single().NextText);
    }

    [Fact]
    public void Every_change_is_logged_the_chain_is_valid_and_the_full_number_never_appears_in_the_log()
    {
        var (svc, open) = New();
        var id = svc.AddAccount(Acc(), "1234567890");
        svc.UpdateAccount(new BankAccount { Id = id, BankName = "Commercial Bank", AccountName = "ABC Pvt Ltd" }, "9876543210");
        svc.RevealNumber(id);
        var book = svc.AddBook(id, 101, 150);
        svc.SetBookActive(book, false);

        using var c = open();
        var actions = c.Query<string>("SELECT action FROM audit_log ORDER BY id").ToList();
        Assert.Equal(new[]
        {
            "BANK_ACCOUNT_ADDED", "BANK_ACCOUNT_EDITED", "BANK_ACCOUNT_NUMBER_CHANGED",
            "ACCOUNT_NUMBER_VIEWED", "CHEQUE_BOOK_ADDED", "CHEQUE_BOOK_DEACTIVATED"
        }, actions);

        Assert.True(new AuditWriter(c).Verify().Ok);
        Assert.Equal(0, c.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM audit_log WHERE details LIKE '%1234567890%' OR details LIKE '%9876543210%'"));
    }

    [Fact]
    public void Admin_can_delete_account_with_no_cheques()
    {
        var (svc, open) = New();
        var id = svc.AddAccount(Acc(), "1234567890");
        var admin = new BankAccountService(open, "admin", Convert.FromHexString(new string('a', 64)));
        admin.AddBook(id, 101, 150);

        admin.DeleteAccount(id);

        using var c = open();
        Assert.Equal(0, c.ExecuteScalar<long>("SELECT COUNT(*) FROM bank_account WHERE id = @id", new { id }));
        Assert.Equal(0, c.ExecuteScalar<long>("SELECT COUNT(*) FROM cheque_book WHERE bank_account_id = @id", new { id }));
    }

    [Fact]
    public void Admin_cannot_delete_account_after_a_cheque_was_written()
    {
        var (svc, open) = New();
        var id = svc.AddAccount(Acc(), "1234567890");
        var book = svc.AddBook(id, 101, 150);
        using (var c = open())
            c.Execute(@"INSERT INTO cheque (cheque_book_id, cheque_number, created_by, created_at)
                        VALUES (@book, 101, 'accountant', '2026-11-19T00:00:00Z')", new { book });
        var admin = new BankAccountService(open, "admin", Convert.FromHexString(new string('a', 64)));

        var error = Assert.Throws<InvalidOperationException>(() => admin.DeleteAccount(id));

        Assert.Contains("1 cheque(s)", error.Message);
        Assert.Single(svc.ListAccounts(false));
    }
}