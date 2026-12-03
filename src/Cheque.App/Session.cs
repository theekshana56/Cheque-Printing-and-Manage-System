using System.Security.Cryptography;

namespace Cheque.App;

public static class Session
{
    public static string UserName { get; private set; } = "";
    public static string Role { get; private set; } = "";
    public static string DisplayName { get; private set; } = "";     // the person's name as shown, e.g. "Nimal Perera"
    public static byte[]? MasterKey { get; private set; }     // null on a PC connected to the server: the key stays there

    // Reads and writes protected values (account numbers, the mail password)
    public static Cheque.Security.FieldCipher? Cipher { get; private set; }

    // What this person's role allows (user roles, like QuickBooks). The Admin is never limited by it.
    public static Cheque.Core.UserAccess Access { get; set; } = Cheque.Core.UserAccess.Standard;
    public static bool IsAdmin => Role == "admin";

    public static string KeyHex =>
        Convert.ToHexString(MasterKey ?? throw new InvalidOperationException("Not logged in"));

    public static void Start(string user, string role, byte[] master, string? displayName = null)
    {
        UserName = user; Role = role; MasterKey = master;
        Cipher = Cheque.Security.FieldCipher.FromMaster(master);
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? (role == "admin" ? "Admin" : user) : displayName;
        // Signed in on this PC itself: the server and the other PCs can see it (one computer per person)
        if (AppPaths.Company is { } company) Cheque.Data.LocalSignIn.Begin(company, user, DisplayName);
    }

    // Signed in on the shared server: only the value key comes to this PC
    public static void StartConnected(string user, string role, string displayName, Cheque.Security.FieldCipher cipher)
    {
        UserName = user; Role = role; MasterKey = null; Cipher = cipher;
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? (role == "admin" ? "Admin" : user) : displayName;
    }

    // After the person changes their own name in "My profile"
    public static void Rename(string displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName)) DisplayName = displayName.Trim();
    }

    public static void Clear()
    {
        Cheque.Data.LocalSignIn.End();
        if (MasterKey != null) CryptographicOperations.ZeroMemory(MasterKey);
        Cipher?.Wipe();
        if (ServerConnection.Client?.Ticket != null) ServerConnection.Client.Logout();
        MasterKey = null; Cipher = null; UserName = ""; Role = ""; DisplayName = "";
        Access = Cheque.Core.UserAccess.Standard;
    }
}