using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cheque.Core;

// The small signed file (update.json) that tells the program a newer version exists
public class UpdateManifest
{
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";          // where the installer can be downloaded (https only)
    public string Sha256 { get; set; } = "";       // fingerprint of the installer file
    public string Notes { get; set; } = "";
    public string Released { get; set; } = "";
    public string Signature { get; set; } = "";    // made with the vendor's private update key
}

public static class UpdateRules
{
    // Where C-Range publishes the newest version (the PCs and the main PC's automatic update read it)
    public const string ReleaseAddress =
        "https://github.com/theekshana56/Cheque-System-Releases/releases/latest/download/update.json";

    public const long MaxInstallerBytes = 600L * 1024 * 1024;
    public const int MaxManifestChars = 65536;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    // Exactly what is signed: the version, the download address and the installer's fingerprint
    public static string SignedText(UpdateManifest m)
        => $"ChequeSystem-update|{m.Version}|{m.Url}|{m.Sha256.ToLowerInvariant()}";

    public static void Sign(UpdateManifest m, ECDsa privateKey)
        => m.Signature = Convert.ToBase64String(privateKey.SignData(Encoding.UTF8.GetBytes(SignedText(m)), HashAlgorithmName.SHA256));

    public static bool IsSigned(UpdateManifest m, byte[] publicKeySpki)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKeySpki, out _);
            return key.VerifyData(Encoding.UTF8.GetBytes(SignedText(m)), Convert.FromBase64String(m.Signature), HashAlgorithmName.SHA256);
        }
        catch { return false; }
    }

    // null when the file is well formed, otherwise what is wrong with it
    public static string? Problem(UpdateManifest m)
    {
        if (!TryVersion(m.Version, out _)) return "The update file has no valid version number.";
        if (!Uri.TryCreate(m.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "The update must be downloaded over https.";
        if (m.Sha256.Length != 64 || !m.Sha256.All(Uri.IsHexDigit)) return "The update file has no valid fingerprint.";
        if (string.IsNullOrWhiteSpace(m.Signature)) return "The update file is not signed.";
        if ((m.Notes ?? "").Length > 4000) return "The update notes are too long.";
        return null;
    }

    public static bool TryVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (!Version.TryParse(text, out var v)) return false;
        version = new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
        return true;
    }

    public static bool IsNewer(string offered, string current)
        => TryVersion(offered, out var o) && TryVersion(current, out var c) && o > c;

    public static UpdateManifest Parse(string json)
    {
        if (json.Length > MaxManifestChars) throw new InvalidOperationException("The update file is too large.");
        try { return JsonSerializer.Deserialize<UpdateManifest>(json, Json) ?? throw new InvalidOperationException(); }
        catch (Exception) { throw new InvalidOperationException("The update file could not be read."); }
    }

    public static string ToJson(UpdateManifest m) => JsonSerializer.Serialize(m, Json);

    public static string Sha256Of(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }
}
