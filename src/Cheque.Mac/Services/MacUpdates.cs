using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using Cheque.Core;

namespace Cheque.Mac;

// Program updates for the Mac app. Works like the Windows version: a small update file signed with the
// vendor's key says which version is newest, where its .dmg is and its fingerprint (sha256).
// The Mac update files live in one fixed GitHub release called "mac", one file for each kind of Mac:
//   update-mac-arm64.json  (Apple chip: M1, M2 ...)    update-mac-x64.json  (Intel)
public static class MacUpdates
{
    private const string Repo = "theekshana56/Cheque-System-Releases";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    public static string Arch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    public static string Address => $"https://github.com/{Repo}/releases/download/mac/update-mac-{Arch}.json";

    public static string CurrentVersion => Ui.Version;

    private static byte[]? PublicKey()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "update-public.txt");
            return File.Exists(path) ? Convert.FromBase64String(File.ReadAllText(path).Trim()) : null;
        }
        catch { return null; }
    }

    // Reads the update file and proves it was signed by C-Range
    public static async Task<UpdateManifest> CheckAsync(CancellationToken ct)
    {
        var key = PublicKey() ?? throw new InvalidOperationException(
            "This copy of the program has no update key, so it cannot check for updates.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));

        string text;
        try
        {
            using var response = await Http.GetAsync(Address, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new InvalidOperationException("No Mac version has been published yet.");
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > UpdateRules.MaxManifestChars)
                throw new InvalidOperationException("The update file is too large.");
            text = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("The update server did not answer. Check the internet connection and try again.");
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Could not reach the update server: " + ex.Message);
        }

        var manifest = UpdateRules.Parse(text);
        var problem = UpdateRules.Problem(manifest);
        if (problem != null) throw new InvalidOperationException(problem);
        if (!UpdateRules.IsSigned(manifest, key))
            throw new InvalidOperationException("This update file was not signed by C-Range, so it is not trusted.");
        // A Windows update file is signed with the same key: never take an .exe on a Mac
        if (!new Uri(manifest.Url).AbsolutePath.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This update is not for a Mac.");
        return manifest;
    }

    public static bool IsNewer(UpdateManifest m) => UpdateRules.IsNewer(m.Version, CurrentVersion);

    // Downloads the .dmg into Downloads and proves it is exactly the file that was signed. Returns its path.
    public static async Task<string> DownloadAsync(UpdateManifest manifest, IProgress<double>? progress, CancellationToken ct)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"ChequeSystem-{manifest.Version}-{Arch}.dmg");
        var part = path + ".part";

        try
        {
            using var response = await Http.GetAsync(manifest.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            if (total > UpdateRules.MaxInstallerBytes) throw new InvalidOperationException("The download is larger than expected.");

            await using (var source = await response.Content.ReadAsStreamAsync(ct))
            await using (var target = File.Create(part))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    if (done > UpdateRules.MaxInstallerBytes) throw new InvalidOperationException("The download is larger than expected.");
                    if (total > 0) progress?.Report((double)done / total);
                }
            }

            if (!string.Equals(UpdateRules.Sha256Of(part), manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The downloaded file does not match the signed update, so it was thrown away.");

            File.Move(part, path, true);
            return path;
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
        }
    }

    // Opens the .dmg in Finder. The person drags Cheque System onto Applications (replacing the old one) and opens it again.
    public static void OpenDmg(string path)
    {
        if (!OperatingSystem.IsMacOS()) throw new InvalidOperationException("The update can only be installed on a Mac.");
        using var p = Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { path }, UseShellExecute = false });
    }
}
