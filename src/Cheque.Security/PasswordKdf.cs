using System.Text;
using Konscious.Security.Cryptography;

namespace Cheque.Security;

public static class PasswordKdf
{
    public static byte[] DeriveKey(string password, byte[] salt)
    {
        using var argon = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            DegreeOfParallelism = 2,
            Iterations = 3,
            MemorySize = 65536        // 64 MB
        };
        return argon.GetBytes(32);    // 32 bytes = a 256-bit key
    }
}