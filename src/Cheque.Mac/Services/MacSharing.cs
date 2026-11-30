using System.Diagnostics;
using System.Text.Json;
using Cheque.Data;
using Cheque.Data.Remote;

namespace Cheque.Mac;

// On the main Mac: shares company files with the office, like the Windows main PC does:
//  - the Cheque System Server runs in the background (started by macOS for this user, again after every restart)
//  - the company file's folder is shared in System Settings › Sharing › File Sharing, so other computers can open it
//  - a .nd file next to each shared company file tells the other computers where the server is
// The database and its key file are readable only by this Mac user: other computers only read the .nd file.
public static class MacSharing
{
    public const string Label = "lk.crange.chequesystem.server";

    // Put next to the program when it is installed (in development: published into bin/…/server)
    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "server", "ChequeServer");
    public static bool ExeFound => File.Exists(ExePath);

    private static string PlistFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                                    "Library", "LaunchAgents", Label + ".plist");
    private static string InfoFile => Path.Combine(MacPaths.DataDir, "server-info.json");
    private static string LogFile => Path.Combine(MacPaths.DataDir, "logs", "server.log");

    public enum State { NotInstalled, Stopped, Running }

    public record Info(int Port, string Machine, string Pin, List<string> Addresses, DateTime WrittenUtc);

    private static string Uid() => Run("/usr/bin/id", "-u").Output.Trim();

    public static State Status()
    {
        if (!File.Exists(PlistFile)) return State.NotInstalled;
        var (code, output) = Run("/bin/launchctl", "print", $"gui/{Uid()}/{Label}");
        return code == 0 && output.Contains("state = running") ? State.Running : State.Stopped;
    }

    public static Info? ReadInfo()
    {
        try
        {
            if (!File.Exists(InfoFile)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(InfoFile));
            var r = doc.RootElement;
            var addresses = r.TryGetProperty("addresses", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
                : new List<string>();
            return new Info(r.GetProperty("port").GetInt32(), r.GetProperty("machine").GetString() ?? Environment.MachineName,
                            r.TryGetProperty("pin", out var p) ? p.GetString() ?? "" : "", addresses, File.GetLastWriteTimeUtc(InfoFile));
        }
        catch { return null; }
    }

    public static void WriteNdFiles()
    {
        var info = ReadInfo();
        if (info == null || info.Pin.Length == 0) return;
        foreach (var c in SharedCompanies.List(MacPaths.DataDir))
        {
            NdFile.Write(c, new NdInfo(info.Machine, info.Addresses, info.Port, info.Pin, c.Id));
            Protect(c);
        }
    }

    // Only this Mac user (and so the server, which runs as this user) can read the data; others only see the .nd file
    public static void Protect(CompanyInfo c)
    {
        if (OperatingSystem.IsWindows()) return;          // only on a Mac (Windows uses its own folder rights)
        const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        foreach (var f in new[] { c.DbFile, c.KeyFile, c.DbFile + "-wal", c.DbFile + "-shm" })
            try { if (File.Exists(f)) File.SetUnixFileMode(f, owner); } catch { }
        try { if (File.Exists(c.NdFile)) File.SetUnixFileMode(c.NdFile, owner | UnixFileMode.GroupRead | UnixFileMode.OtherRead); } catch { }
        try
        {
            if (Directory.Exists(c.BackupFolder))
                File.SetUnixFileMode(c.BackupFolder, owner | UnixFileMode.UserExecute);
        }
        catch { }
    }

    // What other computers open. Windows: \\MAC-NAME\Folder\Company.chq; another Mac: Finder › Connect to Server smb://MAC-NAME
    public static string WindowsPath(CompanyInfo c)
        => $@"\\{Environment.MachineName}\{Path.GetFileName(c.Folder.TrimEnd('/'))}\{Path.GetFileName(c.File)}";

    public static string MacAddress => $"smb://{Environment.MachineName}.local";

    // Starts the server now and at every sign-in to this Mac, and restarts it if it stops
    public static void Start(int port = RemoteProtocol.DefaultPort)
    {
        if (!ExeFound) throw new InvalidOperationException("The server part of the program was not found next to the program.");
        Directory.CreateDirectory(Path.GetDirectoryName(PlistFile)!);
        Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
        File.WriteAllText(PlistFile, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key><string>{Label}</string>
              <key>ProgramArguments</key><array><string>{Xml(ExePath)}</string></array>
              <key>WorkingDirectory</key><string>{Xml(Path.GetDirectoryName(ExePath)!)}</string>
              <key>RunAtLoad</key><true/>
              <key>KeepAlive</key><true/>
              <key>ThrottleInterval</key><integer>10</integer>
              <key>StandardOutPath</key><string>{Xml(LogFile)}</string>
              <key>StandardErrorPath</key><string>{Xml(LogFile)}</string>
            </dict>
            </plist>
            """);
        var uid = Uid();
        Run("/bin/launchctl", "bootout", $"gui/{uid}/{Label}");
        var (code, output) = Run("/bin/launchctl", "bootstrap", $"gui/{uid}", PlistFile);
        if (code != 0 && !output.Contains("already"))
            throw new InvalidOperationException("macOS did not start the server: " + output.Trim());
        Run("/bin/launchctl", "kickstart", $"gui/{uid}/{Label}");
    }

    public static void Stop()
    {
        Run("/bin/launchctl", "bootout", $"gui/{Uid()}/{Label}");
        try { File.Delete(PlistFile); } catch { }
    }

    // System Settings › General › Sharing, where File Sharing is turned on and the folder added
    public static void OpenSharingSettings()
    {
        try { Process.Start("/usr/bin/open", new[] { "x-apple.systempreferences:com.apple.Sharing-Settings.extension" }); }
        catch { Process.Start("/usr/bin/open", new[] { "/System/Library/PreferencePanes/SharingPref.prefPane" }); }
    }

    public static void ShowInFinder(string path)
    {
        try { Process.Start("/usr/bin/open", new[] { "-R", path }); } catch { }
    }

    private static string Xml(string s) => System.Security.SecurityElement.Escape(s) ?? s;

    private static (int Code, string Output) Run(string exe, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args) info.ArgumentList.Add(a);
            using var p = Process.Start(info)!;
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(30_000);
            return (p.ExitCode, output);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
