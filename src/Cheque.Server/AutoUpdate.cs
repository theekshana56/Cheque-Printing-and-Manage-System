using System.Diagnostics;
using Cheque.Core;

namespace Cheque.Server;

// Keeps the main PC's server running and up to date, so nobody has to go to the main PC after a release.
// Run every 5 minutes by the Windows task "Cheque System Updater" (as the system account: installing needs it).
// The task is made when the Admin turns on sharing, and by the installer on a main PC that already shares.
//  1. The server is set up but stopped (e.g. an update did not start it again): start it.
//  2. A newer version signed by C-Range is out, and a PC asked for it (that PC already runs it) or it is
//     quiet time (before 8:00 or after 19:00): copy the company files, then install the update silently.
public static class AutoUpdate
{
    public const string TaskName = "Cheque System Updater";
    private const string ServiceName = ServiceSetup.ServiceName;

    // Written when a PC asks for an update. Anyone may write it: only a newer version signed by C-Range is installed.
    private static string RequestFile(ServerPaths p) => Path.Combine(p.DataDir, "update-request.txt");

    // Written by the installer while it runs, so the server is not started in the middle of an update
    private static string InstallingFile(ServerPaths p) => Path.Combine(p.DataDir, "installing.txt");

    // In the program's own folder (Program Files): only Administrators and this task can write there,
    // so the checked installer cannot be swapped before it runs
    private static string AppDir => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
    private static string UpdatesDir => Path.Combine(AppDir, "updates");
    private static string LastCheckFile => Path.Combine(UpdatesDir, "last-check.txt");

    // False: the Admin turned automatic updates off (Settings > Program updates)
    public static bool Request(ServerPaths paths)
    {
        if (!Cheque.Data.AutoUpdateSetting.IsOn(paths.DataDir)) return false;
        Directory.CreateDirectory(paths.DataDir);
        File.WriteAllText(RequestFile(paths), DateTime.UtcNow.ToString("o"));
        return true;
    }

    public static async Task<int> Run(ServerPaths paths)
    {
        if (!OperatingSystem.IsWindows()) return 0;
        ServerLog.Init(paths);
        try
        {
            var state = ServiceState();
            if (state == null) return 0;                    // not a main PC (sharing is off)
            if (Installing(paths)) return 0;                // the installer is busy: it starts the server itself

            if (state == "STOPPED")
            {
                ServerLog.Write("The server was stopped: starting it again.");
                ServiceSetup.Run("sc.exe", "start " + ServiceName);
            }

            var requested = File.Exists(RequestFile(paths));
            if (requested) try { File.Delete(RequestFile(paths)); } catch { }

            // Turned off by the Admin: keep the server running, but install nothing
            if (!Cheque.Data.AutoUpdateSetting.IsOn(paths.DataDir)) return 0;

            var last = LastCheck();
            if (requested ? last > DateTime.UtcNow.AddMinutes(-2)                          // asked again at once
                          : !QuietTime() || last > DateTime.UtcNow.AddHours(-4)) return 0;

            Directory.CreateDirectory(UpdatesDir);
            File.WriteAllText(LastCheckFile, DateTime.UtcNow.ToString("o"));
            await CheckAndInstall(paths, requested);
        }
        catch (Exception ex) { ServerLog.Write("Automatic update: " + ex.Message); }
        return 0;
    }

    private static async Task CheckAndInstall(ServerPaths paths, bool requested)
    {
        var keyFile = Path.Combine(AppDir, "update-public.txt");
        if (!File.Exists(keyFile)) { ServerLog.Write("Automatic update: the update key is missing."); return; }
        var key = Convert.FromBase64String(File.ReadAllText(keyFile).Trim());

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        var text = await http.GetStringAsync(UpdateRules.ReleaseAddress);
        var offer = UpdateRules.Parse(text);
        var problem = UpdateRules.Problem(offer);
        if (problem != null) throw new InvalidOperationException(problem);
        if (!UpdateRules.IsSigned(offer, key))
            throw new InvalidOperationException("The update file was not signed by C-Range, so it was ignored.");

        var current = Api.ServerVersion;
        if (!UpdateRules.IsNewer(offer.Version, current))
        {
            if (requested) ServerLog.Write($"Automatic update: asked by a PC, but {current} is already the newest version.");
            return;
        }

        ServerLog.Write($"Automatic update: version {offer.Version} is out (this main PC runs {current})" +
                        (requested ? ", asked by a PC" : "") + ". Downloading it.");

        // Download and prove it is exactly the signed installer
        foreach (var old in Directory.GetFiles(UpdatesDir, "ChequeSystem-Setup-*.exe"))
            try { File.Delete(old); } catch { }
        var installer = Path.Combine(UpdatesDir, $"ChequeSystem-Setup-{offer.Version}.exe");
        using (var response = await http.GetAsync(offer.Url, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > UpdateRules.MaxInstallerBytes)
                throw new InvalidOperationException("The download is larger than expected.");
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var target = File.Create(installer);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                done += read;
                if (done > UpdateRules.MaxInstallerBytes) throw new InvalidOperationException("The download is larger than expected.");
                await target.WriteAsync(buffer.AsMemory(0, read));
            }
        }
        if (!string.Equals(UpdateRules.Sha256Of(installer), offer.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(installer); } catch { }
            throw new InvalidOperationException("The downloaded file does not match the signed update, so it was thrown away.");
        }

        // Stop the server, so the company files are complete and nobody changes them, then keep a copy of each
        File.WriteAllText(InstallingFile(paths), DateTime.UtcNow.ToString("o"));
        ServiceSetup.Run("sc.exe", "stop " + ServiceName);
        for (var i = 0; i < 30 && ServiceState() != "STOPPED"; i++) await Task.Delay(1000);
        try
        {
            CopyCompanies(paths, offer.Version);
        }
        catch (Exception ex)
        {
            ServerLog.Write("Automatic update stopped: could not copy the company files first (" + ex.Message + "). " +
                            "Nothing was changed.");
            try { File.Delete(InstallingFile(paths)); } catch { }
            ServiceSetup.Run("sc.exe", "start " + ServiceName);
            return;
        }

        // Hand over to the installer: it replaces the program and starts the server again (no window, no questions)
        ServerLog.Write($"Automatic update: installing version {offer.Version}.");
        var log = Path.Combine(UpdatesDir, "install.log");
        try
        {
            Process.Start(new ProcessStartInfo(installer,
                $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /AUTO=1 /LOG=\"{log}\"") { UseShellExecute = false });
        }
        catch
        {
            try { File.Delete(InstallingFile(paths)); } catch { }
            ServiceSetup.Run("sc.exe", "start " + ServiceName);
            throw;
        }
    }

    // Each shared company's files, as they are, next to its backups: "C-Range backups\before-update-1.3.13-20261202-0715"
    private static void CopyCompanies(ServerPaths paths, string version)
    {
        foreach (var c in paths.Companies())
        {
            if (!File.Exists(c.DbFile)) continue;
            var to = Path.Combine(c.BackupFolder, $"before-update-{version}-{DateTime.Now:yyyyMMdd-HHmm}");
            Directory.CreateDirectory(to);
            foreach (var f in new[] { c.DbFile, c.DbFile + "-wal", c.DbFile + "-shm", c.KeyFile })
                if (File.Exists(f)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            ServerLog.Write($"Copied {c.Name} to {to} before the update.");
        }
    }

    // null: the server is not set up on this PC
    private static string? ServiceState()
    {
        var (code, output) = ServiceSetup.Run("sc.exe", "query " + ServiceName);
        if (code == 1060 || output.Contains("1060")) return null;
        if (output.Contains("RUNNING")) return "RUNNING";
        if (output.Contains("STOPPED")) return "STOPPED";
        return "PENDING";
    }

    private static bool Installing(ServerPaths paths)
    {
        var f = InstallingFile(paths);
        return File.Exists(f) && File.GetLastWriteTimeUtc(f) > DateTime.UtcNow.AddMinutes(-30);
    }

    private static DateTime LastCheck()
    {
        try { return File.Exists(LastCheckFile) ? File.GetLastWriteTimeUtc(LastCheckFile) : DateTime.MinValue; }
        catch { return DateTime.MinValue; }
    }

    private static bool QuietTime() => DateTime.Now.Hour < 8 || DateTime.Now.Hour >= 19;
}
