using System.Security.Cryptography;

namespace Cheque.Security;

// Encrypts and reads single protected values (bank account numbers, the mail password).
// On one PC it is made from the database key. On a PC connected to the shared server it is made from the
// value key the server gives at sign-in, which cannot open the database.
public sealed class FieldCipher
{
    private readonly byte[] _key;

    private FieldCipher(byte[] fieldKey) => _key = fieldKey;

    public static FieldCipher FromMaster(byte[] masterKey) => new(FieldCrypto.FieldKeyFor(masterKey));

    public static FieldCipher FromFieldKey(byte[] fieldKey) => new((byte[])fieldKey.Clone());

    public string Protect(string plain) => FieldCrypto.ProtectWithFieldKey(plain, _key);

    public string Unprotect(string stored) => FieldCrypto.UnprotectWithFieldKey(stored, _key);

    // At sign-out: the key is wiped from memory
    public void Wipe() => CryptographicOperations.ZeroMemory(_key);
}
