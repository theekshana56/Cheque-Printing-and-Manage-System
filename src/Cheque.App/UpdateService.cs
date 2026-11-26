using System;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Cheque.Core;

namespace Cheque.App;

public static class UpdateService


{

    public const string UpdateAddress =
    "https://github.com/theekshana56/Cheque-System-Releases/releases/latest/download/update.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    public static string CurrentVersion
    {
        get
        {
            var v = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0)).ToString();
        }
    }

    // The vendor's public update key, shipped next to the program (update-public.txt)
    public static byte[]? PublicKey()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "update-public.txt");
            return File.Exists(path) ? Convert.FromBase64String(File.ReadAllText(path).Trim()) : null;
        }
        catch { return null; }
    }

    // Reads update.json from the address and proves it was signed by the vendor
    public static async Task<UpdateManifest> CheckAsync(string address, CancellationToken ct)
    {
        var key = PublicKey() ?? throw new InvalidOperationException(
            "This copy of the program has no update key, so it cannot check for updates.");
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("The update address must start with https://");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));

        string text;
        try
        {
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            var kind = response.Content.Headers.ContentType?.MediaType ?? "";
            if (kind.Contains("html", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "That address is a web page, not the update file. It should end with /releases/latest/download/update.json");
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
        return manifest;
    }

    // Downloads the installer and proves it is exactly the file that was signed
    public static async Task DownloadAsync(UpdateManifest manifest, string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(manifest.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? 0;
        if (total > UpdateRules.MaxInstallerBytes) throw new InvalidOperationException("The download is larger than expected.");

        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var target = File.Create(path))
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

        if (!string.Equals(UpdateRules.Sha256Of(path), manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(path); } catch { }
            throw new InvalidOperationException("The downloaded file does not match the signed update, so it was thrown away.");
        }
    }
}
