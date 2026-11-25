using System.Security.Cryptography;
using System.Text.Json;

namespace Cheque.Security;

public class KeySlot
{
    public string Name { get; set; } = "";
    public string Salt { get; set; } = "";      // empty for the recovery and vendor slots
    public string Wrapped { get; set; } = "";
    public bool MustChange { get; set; }
}

public class KeyFile
{
    public int Version { get; set; } = 1;
    public List<KeySlot> Slots { get; set; } = new();
}

public static class KeyVault
{
    // First run: creates the key file, returns the recovery key to show ONCE
    public static string Create(string keyFilePath, string adminPassword,
                                string accountantPassword, byte[]? vendorPublicKey = null)
    {
        var master = RandomNumberGenerator.GetBytes(32);
        var file = new KeyFile();

        file.Slots.Add(MakePasswordSlot("admin", adminPassword, master));
        file.Slots.Add(MakePasswordSlot("accountant", accountantPassword, master));

        var recovery = RandomNumberGenerator.GetBytes(32);
        file.Slots.Add(new KeySlot
        {
            Name = "recovery",
            Wrapped = Convert.ToBase64String(KeyWrap.Wrap(master, recovery))
        });

        if (vendorPublicKey != null)
            file.Slots.Add(MakeVendorSlot(vendorPublicKey, master));

        File.WriteAllText(keyFilePath,
            JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));

        CryptographicOperations.ZeroMemory(master);
        return FormatRecoveryKey(recovery);
    }

    // Login: returns the master key, or null if the password is wrong
    public static byte[]? UnlockWithPassword(string keyFilePath, string slotName, string password)
    {
        var slot = LoadSlot(keyFilePath, slotName);
        if (slot == null) return null;
        var key = PasswordKdf.DeriveKey(password, Convert.FromBase64String(slot.Salt));
        return KeyWrap.Unwrap(Convert.FromBase64String(slot.Wrapped), key);
    }

    // Forgot password: use the recovery key text
    public static byte[]? UnlockWithRecovery(string keyFilePath, string recoveryText)
    {
        var slot = LoadSlot(keyFilePath, "recovery");
        if (slot == null) return null;
        try
        {
            var key = Convert.FromHexString(recoveryText.Replace("-", "").Replace(" ", ""));
            return KeyWrap.Unwrap(Convert.FromBase64String(slot.Wrapped), key);
        }
        catch (FormatException) { return null; }
    }

    // True only if this text really opens the recovery slot
    public static bool VerifyRecoveryKey(string keyFilePath, string recoveryText)
        => UnlockWithRecovery(keyFilePath, recoveryText) is not null;

    // Makes a new recovery key and replaces the old one (admin must be logged in)
    public static string RegenerateRecoveryKey(string keyFilePath, byte[] master)
    {
        var file = JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(keyFilePath))!;
        var recovery = RandomNumberGenerator.GetBytes(32);

        file.Slots.RemoveAll(s => s.Name == "recovery");
        file.Slots.Add(new KeySlot
        {
            Name = "recovery",
            Wrapped = Convert.ToBase64String(KeyWrap.Wrap(master, recovery))
        });

        File.WriteAllText(keyFilePath,
            JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
        return FormatRecoveryKey(recovery);
    }

    // Vendor recovery: opens the vendor slot, makes a NEW admin slot with a temporary password.
    // Writes a new file (keyFilePath + ".recovered") and leaves the original untouched.
    public static bool VendorResetAdmin(string keyFilePath, RSA vendorPrivateKey, string tempPassword)
    {
        var file = JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(keyFilePath))!;
        var vendorSlot = file.Slots.FirstOrDefault(s => s.Name.StartsWith("vendor"));
        if (vendorSlot == null) return false;

        byte[] master;
        try
        {
            master = vendorPrivateKey.Decrypt(
                Convert.FromBase64String(vendorSlot.Wrapped), RSAEncryptionPadding.OaepSHA256);
        }
        catch (CryptographicException) { return false; }

        file.Slots.RemoveAll(s => s.Name == "admin");
        var newAdmin = MakePasswordSlot("admin", tempPassword, master);
        newAdmin.MustChange = true;                 // the app will force a new password at login
        file.Slots.Add(newAdmin);

        File.WriteAllText(keyFilePath + ".recovered",
            JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));

        CryptographicOperations.ZeroMemory(master);
        return true;
    }

    // True if this user must choose a new password at next login (after a vendor reset)
    public static bool MustChangePassword(string keyFilePath, string slotName)
        => LoadSlot(keyFilePath, slotName)?.MustChange ?? false;

    // Replaces a user's password. The caller must already hold the master key
    // (logged in, or unlocked with the recovery key).
    public static void SetPassword(string keyFilePath, string slotName, string newPassword, byte[] master)
    {
        if (slotName != "admin" && slotName != "accountant")
            throw new ArgumentException("Only the admin or accountant password can be set.");

        var file = JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(keyFilePath))!;
        file.Slots.RemoveAll(s => s.Name == slotName);
        file.Slots.Add(MakePasswordSlot(slotName, newPassword, master));   // MustChange is false again

        File.WriteAllText(keyFilePath,
            JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
    }

    // A person changing their OWN password: the current one must be right. Returns false if it is not.
    public static bool ChangePassword(string keyFilePath, string slotName, string currentPassword, string newPassword)
    {
        var master = UnlockWithPassword(keyFilePath, slotName, currentPassword);
        if (master == null) return false;
        try { SetPassword(keyFilePath, slotName, newPassword, master); }
        finally { CryptographicOperations.ZeroMemory(master); }
        return true;
    }

    // ---------- private helpers ----------

    private static KeySlot MakePasswordSlot(string name, string password, byte[] master)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = PasswordKdf.DeriveKey(password, salt);
        return new KeySlot
        {
            Name = name,
            Salt = Convert.ToBase64String(salt),
            Wrapped = Convert.ToBase64String(KeyWrap.Wrap(master, key))
        };
    }

    private static KeySlot MakeVendorSlot(byte[] vendorPublicKey, byte[] master)
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(vendorPublicKey, out _);
        var wrapped = rsa.Encrypt(master, RSAEncryptionPadding.OaepSHA256);
        return new KeySlot { Name = "vendor-v1", Wrapped = Convert.ToBase64String(wrapped) };
    }

    private static KeySlot? LoadSlot(string path, string name)
    {
        var file = JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(path));
        return file?.Slots.FirstOrDefault(s => s.Name == name);
    }

    // 64 hex characters in groups of 8: 1A2B3C4D-....
    private static string FormatRecoveryKey(byte[] key)
    {
        var hex = Convert.ToHexString(key);
        return string.Join("-", Enumerable.Range(0, 8).Select(i => hex.Substring(i * 8, 8)));
    }
}