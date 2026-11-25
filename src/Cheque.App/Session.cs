using System.Security.Cryptography;

namespace Cheque.App;

public static class Session
{
    public static string UserName { get; private set; } = "";
    public static string Role { get; private set; } = "";
    public static byte[]? MasterKey { get; private set; }

    public static string KeyHex =>
        Convert.ToHexString(MasterKey ?? throw new InvalidOperationException("Not logged in"));

    public static void Start(string user, string role, byte[] master)
    {
        UserName = user; Role = role; MasterKey = master;
    }

    public static void Clear()
    {
        if (MasterKey != null) CryptographicOperations.ZeroMemory(MasterKey);
        MasterKey = null; UserName = ""; Role = "";
    }
}