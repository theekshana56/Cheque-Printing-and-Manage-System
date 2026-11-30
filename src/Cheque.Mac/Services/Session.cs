using System.Security.Cryptography;
using Cheque.Security;

namespace Cheque.Mac;

// The person signed in now, and the key that opens the company's data (kept only in memory)
public static class Session
{
    public static string UserName { get; private set; } = "";
    public static string Role { get; private set; } = "";
    public static string DisplayName { get; private set; } = "";
    public static byte[]? MasterKey { get; private set; }
    public static FieldCipher? Cipher { get; private set; }

    public static bool IsAdmin => Role == KeyVault.AdminRole;

    public static string KeyHex => Convert.ToHexString(MasterKey ?? throw new InvalidOperationException("Not signed in."));

    public static void Start(string user, string role, byte[] master, string? displayName = null)
    {
        UserName = user;
        Role = role;
        MasterKey = master;
        Cipher = FieldCipher.FromMaster(master);
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? (role == KeyVault.AdminRole ? "Admin" : user) : displayName;
    }

    public static void Clear()
    {
        if (MasterKey != null) CryptographicOperations.ZeroMemory(MasterKey);
        Cipher?.Wipe();
        MasterKey = null;
        Cipher = null;
        UserName = Role = DisplayName = "";
    }
}
