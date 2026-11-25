using System.Security.Cryptography;
using Cheque.Security;

if (args.Length == 0) { Usage(); return; }

switch (args[0])
{
    case "genkey": GenKey(); break;
    case "reset" when args.Length == 3: Reset(args[1], args[2]); break;
    default: Usage(); break;
}

static void Usage()
{
    Console.WriteLine("Commands:");
    Console.WriteLine("  genkey                              create your vendor key pair (run once)");
    Console.WriteLine("  reset <customer.keys> <vendor-private.key>   reset a customer's admin access");
}

static void GenKey()
{
    Console.Write("Choose a strong password to protect the private key file: ");
    var pw = ReadSecret();

    using var rsa = RSA.Create(4096);
    File.WriteAllBytes("vendor-private.key",
        rsa.ExportEncryptedPkcs8PrivateKey(pw,
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600000)));
    File.WriteAllText("vendor-public.txt", Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()));

    Console.WriteLine("\nCreated:");
    Console.WriteLine("  vendor-private.key  KEEP OFFLINE AND SECRET. Make 2 backup copies.");
    Console.WriteLine("  vendor-public.txt   goes inside the customer app (safe to share).");
}

static void Reset(string keyFile, string privateKeyFile)
{
    Console.Write("Private key password: ");
    var pw = ReadSecret();

    using var rsa = RSA.Create();
    try { rsa.ImportEncryptedPkcs8PrivateKey(pw, File.ReadAllBytes(privateKeyFile), out _); }
    catch (CryptographicException) { Console.WriteLine("\nWrong private key password."); return; }

    var temp = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));   // 16 characters

    if (KeyVault.VendorResetAdmin(keyFile, rsa, temp))
    {
        Console.WriteLine($"\nDone. Send the customer the file: {keyFile}.recovered");
        Console.WriteLine($"Temporary admin password: {temp}");
        Console.WriteLine("They must set a new password at first login.");
    }
    else Console.WriteLine("\nFailed: this key file has no vendor slot, or it was not made for your key.");
}

static string ReadSecret()
{
    var sb = new System.Text.StringBuilder();
    ConsoleKeyInfo k;
    while ((k = Console.ReadKey(true)).Key != ConsoleKey.Enter)
    {
        if (k.Key == ConsoleKey.Backspace && sb.Length > 0) sb.Length--;
        else if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
    }
    return sb.ToString();
}