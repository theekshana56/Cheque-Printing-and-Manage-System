using System.Security.Cryptography;

namespace Cheque.App;

public static class Session
{
    public static string UserName { get; private set; } = "";
    public static string Role { get; private set; } = "";
    public static string DisplayName { get; private set; } = "";     // the person's name as shown, e.g. "Nimal Perera"
    public static byte[]? MasterKey { get; private set; }

    public static string KeyHex =>
        Convert.ToHexString(MasterKey ?? throw new InvalidOperationException("Not logged in"));

    public static void Start(string user, string role, byte[] master, string? displayName = null)
    {
        UserName = user; Role = role; MasterKey = master;
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? (role == "admin" ? "Admin" : user) : displayName;
    }

    // After the person changes their own name in "My profile"
    public static void Rename(string displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName)) DisplayName = displayName.Trim();
    }

    public static void Clear()
    {
        if (MasterKey != null) CryptographicOperations.ZeroMemory(MasterKey);
        MasterKey = null; UserName = ""; Role = ""; DisplayName = "";
    }
}