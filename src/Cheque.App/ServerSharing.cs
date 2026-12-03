using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Cheque.Data;
using Cheque.Data.Remote;

namespace Cheque.App;

// On the main PC: shares company files with the office, like QuickBooks multi-user:
//  - the Cheque System Server (a Windows service, like QuickBooks Database Server Manager)
//  - the company file's folder shared on the network, read-only, so other PCs can browse to the file
//  - a .nd file next to each shared company file, which tells the other PCs where the server is
// Installing a service, sharing a folder and opening the firewall need Administrator rights: Windows asks once.
public static class ServerSharing
{
    public const string ServiceName = "ChequeSystemServer";
    public const string FirewallRule = "Cheque System Server";
    public const string UpdaterTask = "Cheque System Updater";       // keeps the server running and up to date

    // The server runs under its own Windows account with only the rights it needs (not as SYSTEM)
    public const string ServiceAccount = @"NT SERVICE\" + ServiceName;

    // Installed next to the program by the installer
    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "server", "ChequeServer.exe");
    public static bool ExeFound => File.Exists(ExePath);

    private static string InfoFile => Path.Combine(AppPaths.DataDir, "server-info.json");

    public enum State { NotInstalled, Stopped, Starting, Running }

    public static State Status()
    {
        var (code, output) = Run("sc.exe", "query " + ServiceName);
        if (code == 1060 || output.Contains("1060")) return State.NotInstalled;     // "service does not exist"
        if (output.Contains("RUNNING")) return State.Running;
        if (output.Contains("START_PENDING")) return State.Starting;
        return State.Stopped;
    }

    public record Info(int Port, string Machine, string Pin, List<string> Addresses, DateTime WrittenUtc);

    // Written by the server each time it starts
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
                            r.TryGetProperty("pin", out var p) ? p.GetString() ?? "" : "", addresses,
                            File.GetLastWriteTimeUtc(InfoFile));
        }
        catch { return null; }
    }

    // The network name of the folder that holds company files, e.g. "Cheque Company Files"
    public static string ShareName(string folder)
    {
        var leaf = Path.GetFileName(folder.TrimEnd('\\'));
        var clean = new string((leaf.Length == 0 ? "Data" : leaf).Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
        var name = "Cheque " + (clean.Length == 0 ? "Data" : clean);
        return name.Length > 70 ? name[..70] : name;
    }

    // What the other PCs open: \\MAINPC\Cheque Company Files\C-Range.chq
    public static string NetworkPath(CompanyInfo c) => $@"\\{Environment.MachineName}\{ShareName(c.Folder)}\{Path.GetFileName(c.File)}";

    private static IEnumerable<string> SharedFolders()
        => SharedCompanies.List(AppPaths.DataDir).Select(c => c.Folder).Distinct(StringComparer.OrdinalIgnoreCase);

    // The .nd file next to each shared company file (also written by the server every time it starts)
    public static void WriteNdFiles()
    {
        var info = ReadInfo();
        if (info == null || info.Pin.Length == 0) return;
        foreach (var c in SharedCompanies.List(AppPaths.DataDir))
            NdFile.Write(c, new NdInfo(info.Machine, info.Addresses, info.Port, info.Pin, c.Id));
    }

    // Installs and starts the server (it starts with Windows and restarts by itself if it stops), opens its port for
    // this office network only, and shares the company folders. False if the person did not allow it.
    public static bool Start(int port = RemoteProtocol.DefaultPort)
    {
        var script = new StringBuilder($"""
            @echo off
            sc.exe stop {ServiceName} >nul 2>&1
            sc.exe delete {ServiceName} >nul 2>&1
            timeout /t 2 /nobreak >nul
            sc.exe create {ServiceName} binPath= "\"{ExePath}\"" start= delayed-auto obj= "{ServiceAccount}" DisplayName= "Cheque System Server"
            icacls "{AppPaths.DataDir.TrimEnd('\\')}" /grant "{ServiceAccount}":(OI)(CI)M /T >nul 2>&1
            sc.exe description {ServiceName} "Shares the Cheque System company files with the other office PCs."
            sc.exe failure {ServiceName} reset= 86400 actions= restart/10000/restart/10000/restart/60000
            netsh advfirewall firewall delete rule name="{FirewallRule}" >nul 2>&1
            netsh advfirewall firewall add rule name="{FirewallRule}" dir=in action=allow protocol=TCP localport={port} remoteip=localsubnet profile=any
            netsh advfirewall firewall set rule group="@FirewallAPI.dll,-28502" new enable=Yes >nul 2>&1
            schtasks /Create /TN "{UpdaterTask}" /TR "\"{ExePath}\" --auto-update" /SC MINUTE /MO 5 /RU SYSTEM /RL HIGHEST /F >nul 2>&1

            """);
        foreach (var folder in SharedFolders()) script.Append(ShareCommands(folder));
        script.AppendLine($"sc.exe start {ServiceName}");
        return RunAsAdmin(script.ToString());
    }

    // Sharing is already on: share one more company's folder (the server picks the company up by itself)
    public static bool ShareFolder(string folder) => RunAsAdmin("@echo off\r\n" + ShareCommands(folder));

    public static bool Stop()
    {
        var script = new StringBuilder($"""
            @echo off
            sc.exe stop {ServiceName} >nul 2>&1
            timeout /t 2 /nobreak >nul
            sc.exe delete {ServiceName} >nul 2>&1
            schtasks /Delete /TN "{UpdaterTask}" /F >nul 2>&1
            netsh advfirewall firewall delete rule name="{FirewallRule}" >nul 2>&1

            """);
        foreach (var folder in SharedFolders()) script.AppendLine($"net share \"{ShareName(folder)}\" /delete /y >nul 2>&1");
        return RunAsAdmin(script.ToString());
    }

    // Read-only on the network, and only the small .nd files can be opened from other PCs: they can see the company
    // file in the folder and read its .nd file, but the database, its key file and the backups cannot be copied over
    // the network (S-1-5-2 = anyone connecting over the network). The server's own account may work in the folder.
    private static string ShareCommands(string folder)
    {
        var f = folder.TrimEnd('\\');
        return $"""
            net share "{ShareName(folder)}" /delete /y >nul 2>&1
            net share "{ShareName(folder)}"="{f}" /GRANT:Everyone,READ /REMARK:"Cheque System company files"
            icacls "{f}" /grant *S-1-1-0:(OI)(CI)RX >nul 2>&1
            icacls "{f}" /grant "{ServiceAccount}":(OI)(CI)M /T >nul 2>&1
            icacls "{f}" /deny *S-1-5-2:(OI)(IO)(RD) >nul 2>&1
            icacls "{f}\*.nd" /grant *S-1-5-2:(R) >nul 2>&1

            """;
    }

    private static bool RunAsAdmin(string script)
    {
        var file = Path.Combine(Path.GetTempPath(), $"cheque-server-{Guid.NewGuid():N}.cmd");
        File.WriteAllText(file, script.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        try
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{file}\"")
            {
                Verb = "runas",                  // Windows asks: "Do you want to allow this app to make changes?"
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            p?.WaitForExit(90_000);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)     // the person clicked "No"
        {
            return false;
        }
        finally
        {
            try { File.Delete(file); } catch { }
        }
    }

    private static (int Code, string Output) Run(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            })!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            return (p.ExitCode, output);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
