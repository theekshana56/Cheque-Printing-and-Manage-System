using System.Security.Cryptography;
using System.Text;

namespace Cheque.Security;

// Encrypts single values (like a bank account number) before they go into the database.
// The key is derived from the master key, so nothing extra has to be stored or remembered.
public static class FieldCrypto
{
    private const string Prefix = "v1:";

    private static byte[] FieldKey(byte[] masterKey)
        => HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, 32,
                          info: Encoding.UTF8.GetBytes("cheque-field-v1"));

    // The key used for single values only. It cannot open the database, so the shared server can give it to
    // client PCs while the database key itself never leaves the server.
    public static byte[] FieldKeyFor(byte[] masterKey) => FieldKey(masterKey);

    public static string Protect(string plain, byte[] masterKey) => ProtectWithFieldKey(plain, FieldKey(masterKey));

    public static string Unprotect(string stored, byte[] masterKey) => UnprotectWithFieldKey(stored, FieldKey(masterKey));

    public static string ProtectWithFieldKey(string plain, byte[] fieldKey)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length];
        var tag = new byte[16];

        using (var aes = new AesGcm(fieldKey, 16))
            aes.Encrypt(nonce, data, cipher, tag);

        var all = new byte[12 + cipher.Length + 16];
        nonce.CopyTo(all, 0);
        cipher.CopyTo(all, 12);
        tag.CopyTo(all, 12 + cipher.Length);
        return Prefix + Convert.ToBase64String(all);
    }

    // Throws CryptographicException if the key is wrong or the value was tampered with
    public static string UnprotectWithFieldKey(string stored, byte[] fieldKey)
    {
        if (!stored.StartsWith(Prefix))
            throw new FormatException("Unknown protected value format.");

        var all = Convert.FromBase64String(stored.Substring(Prefix.Length));
        var nonce = all[..12];
        var cipher = all[12..^16];
        var tag = all[^16..];
        var plain = new byte[cipher.Length];

        using (var aes = new AesGcm(fieldKey, 16))
            aes.Decrypt(nonce, cipher, tag, plain);

        return Encoding.UTF8.GetString(plain);
    }
}