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

    // What this person's role allows (user roles, like QuickBooks). The Admin is never limited by it.
    public static Cheque.Core.UserAccess Access { get; set; } = Cheque.Core.UserAccess.Standard;

    public static string KeyHex => Convert.ToHexString(MasterKey ?? throw new InvalidOperationException("Not signed in."));

    public static void Start(string user, string role, byte[] master, string? displayName = null)
    {
        UserName = user;
        Role = role;
        MasterKey = master;
        Cipher = FieldCipher.FromMaster(master);
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? (role == KeyVault.AdminRole ? "Admin" : user) : displayName;
        // Signed in on this Mac itself: the server and the other computers can see it (one computer per person)
        if (MacPaths.Company is { } company && !MacPaths.CompanyOnServer) Cheque.Data.LocalSignIn.Begin(company, user, DisplayName);
    }

    // Signed in on the main PC's server: only the value key comes to this Mac
    public static void StartConnected(string user, string role, string displayName, FieldCipher cipher)
    {
        UserName = user;
        Role = role;
        MasterKey = null;
        Cipher = cipher;
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? (role == KeyVault.AdminRole ? "Admin" : user) : displayName;
    }

    // After the Admin changes a name in Users (nobody changes their own name)
    public static void Rename(string displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName)) DisplayName = displayName.Trim();
    }

    public static void Clear()
    {
        Cheque.Data.LocalSignIn.End();
        if (MasterKey != null) CryptographicOperations.ZeroMemory(MasterKey);
        Cipher?.Wipe();
        try { if (ServerConnection.Client?.Ticket != null) ServerConnection.Client.Logout(); } catch { /* signing out must always work */ }
        MasterKey = null;
        Cipher = null;
        UserName = Role = DisplayName = "";
        Access = Cheque.Core.UserAccess.Standard;
    }
}
