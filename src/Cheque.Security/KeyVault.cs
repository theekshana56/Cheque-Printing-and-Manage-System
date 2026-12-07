using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cheque.Security;

public class KeySlot
{
    public string Name { get; set; } = "";
    public string Salt { get; set; } = "";      // empty for the recovery and vendor slots
    public string Wrapped { get; set; } = "";
    public bool MustChange { get; set; }
    public string? Role { get; set; }           // "admin" or "accountant"; empty in older files (taken from the name)
    public string? DisplayName { get; set; }    // the person's name as shown, e.g. "Nimal Perera"

    // 2 = the sign-in name and the role are sealed into the encryption, so editing them in the file
    // stops that sign-in from working. 0 = an older slot: its role is taken from its name, never from the file.
    public int Bind { get; set; }
}

// A person who can sign in
public record UserAccount(string Name, string DisplayName, string Role, bool MustChange)
{
    public bool IsAdmin => Role == KeyVault.AdminRole;
    public string RoleText => IsAdmin ? "Admin" : "Accountant";
}

public class KeyFile
{
    public int Version { get; set; } = 1;
    public List<KeySlot> Slots { get; set; } = new();
}

public static class KeyVault
{
    public const string AdminRole = "admin";
    public const string AccountantRole = "accountant";

    // First run: creates the key file with the Admin only (the Admin adds accountants later).
    // Returns the recovery key to show ONCE.
    public static string Create(string keyFilePath, string adminPassword)
        => Create(keyFilePath, adminPassword, null, null);

    // accountantPassword: only for older setups and tests; null = no accountant yet
    public static string Create(string keyFilePath, string adminPassword,
                                string? accountantPassword, byte[]? vendorPublicKey = null)
    {
        var master = RandomNumberGenerator.GetBytes(32);
        var file = new KeyFile();

        file.Slots.Add(MakePasswordSlot("admin", adminPassword, master, AdminRole, "Admin"));
        if (accountantPassword != null)
            file.Slots.Add(MakePasswordSlot("accountant", accountantPassword, master, AccountantRole, "Accountant"));

        var recovery = RandomNumberGenerator.GetBytes(32);
        file.Slots.Add(new KeySlot
        {
            Name = "recovery",
            Wrapped = Convert.ToBase64String(KeyWrap.Wrap(master, recovery))
        });

        if (vendorPublicKey != null)
            file.Slots.Add(MakeVendorSlot(vendorPublicKey, master));

        // Never over an existing key file: that would make the existing data impossible to open
        if (File.Exists(keyFilePath))
            throw new InvalidOperationException("A key file already exists here. It was not replaced.");
        Save(keyFilePath, file);

        CryptographicOperations.ZeroMemory(master);
        return FormatRecoveryKey(recovery);
    }

    // Login: returns the master key, or null if the password is wrong (or the slot's name or role was edited)
    public static byte[]? UnlockWithPassword(string keyFilePath, string slotName, string password)
    {
        var slot = LoadSlot(keyFilePath, slotName);
        if (slot == null || !IsPersonSlot(slot)) return null;
        var key = PasswordKdf.DeriveKey(password, Convert.FromBase64String(slot.Salt));
        return KeyWrap.Unwrap(Convert.FromBase64String(slot.Wrapped), key,
                              slot.Bind == 2 ? SlotSeal(slot.Name, RoleOf(slot)) : null);
    }

    // After a sign-in with an older slot: seal its name and role into the encryption (done once per person)
    public static void SecureSlot(string keyFilePath, string slotName, string password, byte[] master)
    {
        var file = Load(keyFilePath);
        var old = file.Slots.FirstOrDefault(s => s.Name == slotName && IsPersonSlot(s));
        if (old == null || old.Bind == 2) return;

        var slot = MakePasswordSlot(slotName, password, master, RoleOf(old), old.DisplayName, enforcePolicy: false);
        slot.MustChange = old.MustChange;
        file.Slots[file.Slots.IndexOf(old)] = slot;
        Save(keyFilePath, file);
    }

    public static bool IsSecured(string keyFilePath, string slotName)
        => LoadSlot(keyFilePath, slotName)?.Bind == 2;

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

        Save(keyFilePath, file);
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
        var newAdmin = MakePasswordSlot("admin", tempPassword, master, AdminRole, "Admin");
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
        => ReplacePassword(keyFilePath, slotName, newPassword, master, mustChange: false);

    private static void ReplacePassword(string keyFilePath, string slotName, string newPassword, byte[] master, bool mustChange)
    {
        var file = Load(keyFilePath);
        var old = file.Slots.FirstOrDefault(s => s.Name == slotName && IsPersonSlot(s))
            ?? throw new ArgumentException("There is no user with that name.");

        file.Slots.Remove(old);
        var slot = MakePasswordSlot(slotName, newPassword, master, RoleOf(old), DisplayOf(old));
        slot.MustChange = mustChange;
        file.Slots.Add(slot);
        Save(keyFilePath, file);
    }

    // ===== Users (the Admin adds and removes accountants) =====

    public static List<UserAccount> ListUsers(string keyFilePath)
        => Load(keyFilePath).Slots.Where(IsPersonSlot)
               .Select(s => new UserAccount(s.Name, DisplayOf(s), RoleOf(s), s.MustChange))
               .OrderBy(u => u.Role == AdminRole ? 0 : 1).ThenBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
               .ToList();

    public static UserAccount? FindUser(string keyFilePath, string name)
        => ListUsers(keyFilePath).FirstOrDefault(u => u.Name == name);

    // A sign-in name: 3 to 24 letters, digits, dots, dashes or underscores, stored in lower case
    public static string CleanUserName(string? raw)
    {
        var name = (raw ?? "").Trim().ToLowerInvariant().Replace(' ', '.');
        if (name.Length < 3 || name.Length > 24 || !char.IsAsciiLetterOrDigit(name[0]) ||
            !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            throw new ArgumentException("The sign-in name must be 3 to 24 letters or digits (dots, dashes and underscores are allowed), for example nimal.");
        if (name is "admin" or "recovery" || name.StartsWith("vendor"))
            throw new ArgumentException("That sign-in name is reserved. Please choose another.");
        return name;
    }

    // Adds an accountant with a temporary password. They choose their own password at their first sign-in.
    public static UserAccount AddAccountant(string keyFilePath, string signInName, string displayName,
                                            string tempPassword, byte[] master)
    {
        var name = CleanUserName(signInName);
        var display = (displayName ?? "").Trim();
        if (display.Length == 0) display = name;
        if (display.Length > 60) throw new ArgumentException("The name is too long (60 letters at most).");

        var file = Load(keyFilePath);
        if (file.Slots.Any(s => s.Name == name))
            throw new ArgumentException("There is already a user with that sign-in name.");

        var slot = MakePasswordSlot(name, tempPassword, master, AccountantRole, display);
        slot.MustChange = true;
        file.Slots.Add(slot);
        Save(keyFilePath, file);
        return new UserAccount(name, display, AccountantRole, true);
    }

    // The Admin gives a user a temporary password (they forgot theirs); they must change it at sign-in
    public static void ResetPassword(string keyFilePath, string name, string tempPassword, byte[] master)
        => ReplacePassword(keyFilePath, name, tempPassword, master, mustChange: true);

    // Changes the name a person is shown by (their sign-in name never changes)
    public static void SetDisplayName(string keyFilePath, string name, string displayName)
    {
        var display = (displayName ?? "").Trim();
        if (display.Length == 0) throw new ArgumentException("Please enter the name.");
        if (display.Length > 60) throw new ArgumentException("The name is too long (60 letters at most).");

        var file = Load(keyFilePath);
        var slot = file.Slots.FirstOrDefault(s => s.Name == name && IsPersonSlot(s))
            ?? throw new ArgumentException("There is no user with that name.");
        if (slot.DisplayName == display) return;
        slot.DisplayName = display;
        Save(keyFilePath, file);
    }

    // Removes an accountant. Their past actions stay in the activity log under their name.
    public static void RemoveUser(string keyFilePath, string name)
    {
        var file = Load(keyFilePath);
        var slot = file.Slots.FirstOrDefault(s => s.Name == name && IsPersonSlot(s))
            ?? throw new ArgumentException("There is no user with that name.");
        if (RoleOf(slot) == AdminRole) throw new ArgumentException("The Admin cannot be removed.");
        file.Slots.Remove(slot);
        Save(keyFilePath, file);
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

    // The rules for a NEW password. Not checked at sign-in (SecureSlot re-seals with enforcePolicy:false), so
    // people who already have an older/weaker password can still log in and are not locked out by a new rule.
    public const int MinPasswordLength = 10;
    public static string? PasswordProblem(string? password, string? userName)
    {
        var p = password ?? "";
        if (p.Length < MinPasswordLength)
            return $"The password must be at least {MinPasswordLength} characters.";
        if (p.Distinct().Count() < 4)
            return "That password is too simple. Use a mix of at least a few different letters, numbers or symbols.";
        if (!string.IsNullOrWhiteSpace(userName) && string.Equals(p.Trim(), userName.Trim(), StringComparison.OrdinalIgnoreCase))
            return "The password must not be the same as the sign-in name.";
        return null;
    }

    private static KeySlot MakePasswordSlot(string name, string password, byte[] master,
                                            string? role = null, string? displayName = null, bool enforcePolicy = true)
    {
        if (enforcePolicy && PasswordProblem(password, name) is string problem)
            throw new ArgumentException(problem);
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = PasswordKdf.DeriveKey(password, salt);
        var finalRole = role ?? (name == "admin" ? AdminRole : AccountantRole);
        return new KeySlot
        {
            Name = name,
            Salt = Convert.ToBase64String(salt),
            Wrapped = Convert.ToBase64String(KeyWrap.Wrap(master, key, SlotSeal(name, finalRole))),
            Role = finalRole,
            DisplayName = displayName,
            Bind = 2
        };
    }

    // What is sealed into a person's slot: changing the name or the role in the file breaks the slot
    private static byte[] SlotSeal(string name, string role) => Encoding.UTF8.GetBytes($"cheque-slot-v2|{name}|{role}");

    // A person's slot (has a password), as opposed to the recovery and vendor slots
    private static bool IsPersonSlot(KeySlot s)
        => s.Salt.Length > 0 && s.Name != "recovery" && !s.Name.StartsWith("vendor");

    // A sealed slot's role is checked at every sign-in. An older slot's role field is not trusted at all:
    // only the slot called "admin" is the Admin (that is the only way the program ever made an Admin).
    private static string RoleOf(KeySlot s)
        => s.Bind == 2 && s.Role is AdminRole or AccountantRole ? s.Role
         : s.Name == "admin" ? AdminRole : AccountantRole;

    private static string DisplayOf(KeySlot s)
        => !string.IsNullOrWhiteSpace(s.DisplayName) ? s.DisplayName!
         : s.Name == "admin" ? "Admin"
         : s.Name == "accountant" ? "Accountant"
         : s.Name;

    private static KeyFile Load(string path) => JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(path))!;

    private static void Save(string path, KeyFile file)
    {
        // Written to a new file first, then swapped in, so a power cut cannot leave a half-written key file
        var temp = path + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, true);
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