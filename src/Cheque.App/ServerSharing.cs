using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Cheque.Data.Remote;

namespace Cheque.App;

// On the main PC: turns the Cheque System Server (a Windows service) on and off.
// Installing a service and opening the firewall need Administrator rights, so Windows asks for permission.
public static class ServerSharing
{
    public const string ServiceName = "ChequeSystemServer";
    public const string FirewallRule = "Cheque System Server";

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

    public record Info(int Port, string PairingCode, string Machine, DateTime WrittenUtc);

    // Written by the server each time it starts
    public static Info? ReadInfo()
    {
        try
        {
            if (!File.Exists(InfoFile)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(InfoFile));
            var r = doc.RootElement;
            return new Info(r.GetProperty("port").GetInt32(), r.GetProperty("pairingCode").GetString() ?? "",
                            r.GetProperty("machine").GetString() ?? "", File.GetLastWriteTimeUtc(InfoFile));
        }
        catch { return null; }
    }

    // This PC's addresses on the office network (what the other PCs type)
    public static string[] Addresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString())
                .Where(a => !a.StartsWith("169.254."))
                .Distinct()
                .ToArray();
        }
        catch { return Array.Empty<string>(); }
    }

    // Installs the service (starts with Windows, restarts by itself if it stops), opens the port
    // for this office network only, and starts it. False if the person did not allow it.
    public static bool Start(int port = RemoteProtocol.DefaultPort) => RunAsAdmin($"""
        @echo off
        sc.exe stop {ServiceName} >nul 2>&1
        sc.exe delete {ServiceName} >nul 2>&1
        timeout /t 2 /nobreak >nul
        sc.exe create {ServiceName} binPath= "\"{ExePath}\"" start= delayed-auto DisplayName= "Cheque System Server"
        sc.exe description {ServiceName} "Shares the Cheque System data with the other office PCs."
        sc.exe failure {ServiceName} reset= 86400 actions= restart/10000/restart/10000/restart/60000
        netsh advfirewall firewall delete rule name="{FirewallRule}" >nul 2>&1
        netsh advfirewall firewall add rule name="{FirewallRule}" dir=in action=allow protocol=TCP localport={port} remoteip=localsubnet profile=any
        sc.exe start {ServiceName}
        """);

    public static bool Stop() => RunAsAdmin($"""
        @echo off
        sc.exe stop {ServiceName} >nul 2>&1
        timeout /t 2 /nobreak >nul
        sc.exe delete {ServiceName} >nul 2>&1
        netsh advfirewall firewall delete rule name="{FirewallRule}" >nul 2>&1
        """);

    private static bool RunAsAdmin(string script)
    {
        var file = Path.Combine(Path.GetTempPath(), $"cheque-server-{Guid.NewGuid():N}.cmd");
        File.WriteAllText(file, script);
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
