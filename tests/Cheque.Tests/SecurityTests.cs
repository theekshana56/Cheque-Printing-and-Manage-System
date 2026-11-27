using System.Security.Cryptography;
using System.Text.Json;
using Cheque.Core;
using Cheque.Data;
using Cheque.Security;
using Dapper;
using Xunit;

public class SecurityTests
{
    private static string TempKeys() => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".keys");

    private static void Edit(string path, Action<KeyFile> change)
    {
        var file = JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(path))!;
        change(file);
        File.WriteAllText(path, JsonSerializer.Serialize(file));
    }

    [Fact]
    public void Editing_a_role_or_name_in_the_key_file_stops_that_sign_in()
    {
        var path = TempKeys();
        KeyVault.Create(path, "admin-password-1");
        var master = KeyVault.UnlockWithPassword(path, "admin", "admin-password-1")!;
        KeyVault.AddAccountant(path, "nimal", "Nimal", "temp-password-1", master);
        Assert.NotNull(KeyVault.UnlockWithPassword(path, "nimal", "temp-password-1"));

        // An accountant makes themselves Admin with a text editor
        Edit(path, f => f.Slots.Single(s => s.Name == "nimal").Role = KeyVault.AdminRole);
        Assert.Null(KeyVault.UnlockWithPassword(path, "nimal", "temp-password-1"));

        // ...or takes the Admin's name
        Edit(path, f =>
        {
            f.Slots.Single(s => s.Name == "admin").Name = "old-admin";
            var n = f.Slots.Single(s => s.Name == "nimal");
            n.Name = "admin";
            n.Role = KeyVault.AccountantRole;
        });
        Assert.Null(KeyVault.UnlockWithPassword(path, "admin", "temp-password-1"));
    }

    [Fact]
    public void An_older_slot_ignores_its_role_field_and_is_sealed_at_sign_in()
    {
        var path = TempKeys();
        var master = RandomNumberGenerator.GetBytes(32);
        var salt = RandomNumberGenerator.GetBytes(16);
        var file = new KeyFile();
        file.Slots.Add(new KeySlot
        {
            Name = "nimal",
            Salt = Convert.ToBase64String(salt),
            Wrapped = Convert.ToBase64String(KeyWrap.Wrap(master, PasswordKdf.DeriveKey("old-password-1", salt))),
            Role = KeyVault.AdminRole             // edited by hand in an older file: not believed
        });
        File.WriteAllText(path, JsonSerializer.Serialize(file));

        Assert.Equal(KeyVault.AccountantRole, KeyVault.FindUser(path, "nimal")!.Role);
        var got = KeyVault.UnlockWithPassword(path, "nimal", "old-password-1");
        Assert.Equal(master, got);

        KeyVault.SecureSlot(path, "nimal", "old-password-1", got!);
        Assert.True(KeyVault.IsSecured(path, "nimal"));
        Assert.Equal(master, KeyVault.UnlockWithPassword(path, "nimal", "old-password-1"));
        Assert.Equal(KeyVault.AccountantRole, KeyVault.FindUser(path, "nimal")!.Role);
    }

    [Fact]
    public void A_key_file_is_never_made_over_an_existing_one()
    {
        var path = TempKeys();
        KeyVault.Create(path, "admin-password-1");
        Assert.Throws<InvalidOperationException>(() => KeyVault.Create(path, "other-password-1"));
        Assert.NotNull(KeyVault.UnlockWithPassword(path, "admin", "admin-password-1"));
    }

    [Fact]
    public void A_draft_sent_to_the_printer_is_recorded_and_locked()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft(250_000);

        x.Cheques.LogPrintSent(id, "Office printer", null);

        var c = x.Cheques.Get(id)!;
        Assert.NotNull(c.PrintSentAt);
        Assert.False(c.CanEdit);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.UpdateDraft(id, x.Payee, 99_900, DateTime.Today));

        using (var conn = x.Open())
        {
            Assert.Equal(1, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM audit_log WHERE action = 'CHEQUE_PRINT_SENT'"));
            Assert.ThrowsAny<Exception>(() => conn.Execute("UPDATE cheque SET amount_cents = 100 WHERE id = @id", new { id }));
        }

        // It can still be confirmed as printed (or voided)
        x.Cheques.MarkPrinted(id, "Office printer", null);
        Assert.Equal("PRINTED", x.Cheques.Get(id)!.Status);
    }
}
