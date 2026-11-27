using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Cheque.Server;

// The server's own certificate: it encrypts the connection and proves to the PCs that this is the real server.
// It is made once and kept, encrypted for the Windows account the server runs as (the service account).
public static class ServerCertificate
{
    private static readonly byte[] Entropy = "cheque-server-cert-v1"u8.ToArray();

    public static X509Certificate2 LoadOrCreate(string file)
    {
        if (File.Exists(file))
        {
            try
            {
                var pfx = ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy, DataProtectionScope.CurrentUser);
                return X509CertificateLoader.LoadPkcs12(pfx, null);
            }
            catch (CryptographicException)
            {
                // Made by another Windows account (for example a test run outside the service): make a new one.
                // The PCs will then need the new pairing code once.
                ServerLog.Write("The server certificate belongs to another Windows account. A new one is made.");
                File.Move(file, file + ".old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true);
            }
        }

        var bytes = Create().Export(X509ContentType.Pfx);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser));
        ServerLog.Write("A new server certificate was made.");
        return X509CertificateLoader.LoadPkcs12(bytes, null);
    }

    private static X509Certificate2 Create()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Cheque System Server", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(Environment.MachineName);
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        foreach (var ip in LocalAddresses()) names.AddIpAddress(ip);
        request.CertificateExtensions.Add(names.Build());

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));      // server authentication

        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddDays(-1), now.AddYears(20));
    }

    private static IEnumerable<IPAddress> LocalAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Distinct()
                .ToList();
        }
        catch { return Array.Empty<IPAddress>(); }
    }
}
