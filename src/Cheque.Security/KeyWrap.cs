using System.Security.Cryptography;

namespace Cheque.Security;

public static class KeyWrap
{
    // Locks "secret" using "wrappingKey". Result = nonce + locked data + tag.
    // associatedData is not hidden but is sealed in: if it is changed later, Unwrap fails.
    public static byte[] Wrap(byte[] secret, byte[] wrappingKey, byte[]? associatedData = null)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[secret.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(wrappingKey, 16);
        aes.Encrypt(nonce, secret, cipher, tag, associatedData);
        return nonce.Concat(cipher).Concat(tag).ToArray();
    }

    // Returns the secret, or null if the key is wrong (or the sealed-in data was changed)
    public static byte[]? Unwrap(byte[] blob, byte[] wrappingKey, byte[]? associatedData = null)
    {
        try
        {
            var nonce = blob[..12];
            var cipher = blob[12..^16];
            var tag = blob[^16..];
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(wrappingKey, 16);
            aes.Decrypt(nonce, cipher, tag, plain, associatedData);
            return plain;
        }
        catch (CryptographicException) { return null; }
        catch (ArgumentException) { return null; }      // too short to be a wrapped key
    }
}