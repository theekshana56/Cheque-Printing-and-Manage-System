using System.Security.Cryptography;

namespace Cheque.Security;

public static class KeyWrap
{
    // Locks "secret" using "wrappingKey". Result = nonce + locked data + tag
    public static byte[] Wrap(byte[] secret, byte[] wrappingKey)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[secret.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(wrappingKey, 16);
        aes.Encrypt(nonce, secret, cipher, tag);
        return nonce.Concat(cipher).Concat(tag).ToArray();
    }

    // Returns the secret, or null if the key is wrong
    public static byte[]? Unwrap(byte[] blob, byte[] wrappingKey)
    {
        try
        {
            var nonce = blob[..12];
            var cipher = blob[12..^16];
            var tag = blob[^16..];
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(wrappingKey, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }
        catch (CryptographicException) { return null; }
    }
}