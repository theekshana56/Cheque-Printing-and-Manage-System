using System.Security.Cryptography;
using Cheque.Core;

// Vendor tool for publishing updates.
//   keygen                               makes the signing key pair (once)
//   sign <installer.exe> <version> <https-url> [notes]   makes update.json for a new release

static string Arg(string[] a, int i) => i < a.Length ? a[i] : "";

if (args.Length == 0)
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  keygen");
    Console.WriteLine("  sign <installer.exe> <version> <https-url-of-the-installer> [notes]");
    return 1;
}

switch (args[0].ToLowerInvariant())
{
    case "keygen":
    {
        const string priv = "update-private.key", pub = "update-public.txt";
        if (File.Exists(priv)) { Console.WriteLine($"{priv} already exists. Not overwriting it."); return 1; }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(priv, Convert.ToBase64String(key.ExportPkcs8PrivateKey()));
        File.WriteAllText(pub, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));

        Console.WriteLine($"Made {priv}  (SECRET: keep it offline, never share it, never put it in git)");
        Console.WriteLine($"Made {pub}   (copy it to src\\Cheque.App\\update-public.txt and publish the program again)");
        return 0;
    }

    case "sign":
    {
        var installer = Arg(args, 1);
        var version = Arg(args, 2);
        var url = Arg(args, 3);
        var notes = Arg(args, 4);

        if (!File.Exists(installer)) { Console.WriteLine("The installer file was not found."); return 1; }
        if (!File.Exists("update-private.key")) { Console.WriteLine("update-private.key was not found in this folder. Run keygen first."); return 1; }

        var manifest = new UpdateManifest
        {
            Version = version,
            Url = url,
            Sha256 = UpdateRules.Sha256Of(installer),
            Notes = notes,
            Released = DateTime.Today.ToString("yyyy-MM-dd")
        };

        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText("update-private.key").Trim()), out _);
        UpdateRules.Sign(manifest, key);

        var problem = UpdateRules.Problem(manifest);
        if (problem != null) { Console.WriteLine(problem); return 1; }

        File.WriteAllText("update.json", UpdateRules.ToJson(manifest));
        Console.WriteLine("Made update.json. Upload it, together with the installer, to the place the program checks.");
        Console.WriteLine($"  version {manifest.Version}  sha256 {manifest.Sha256}");
        return 0;
    }

    case "pubkey":
        {
            using var key = ECDsa.Create();
            key.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText("update-private.key").Trim()), out _);
            Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
            return 0;
        }

    default:
        Console.WriteLine("Unknown command.");
        return 1;
}
