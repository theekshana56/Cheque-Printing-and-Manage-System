using System.Diagnostics;

namespace Cheque.Server;

// Run by the installer (as Administrator) with "--prepare-service" on a main PC that already shares its companies:
// moves the server from the SYSTEM account to its own account with only the rights it needs, and makes sure the
// database, key files and backups cannot be copied over the network. Does nothing on a PC that does not share.
public static class ServiceSetup
{
    public const string ServiceName = "ChequeSystemServer";
    public const string Account = @"NT SERVICE\" + ServiceName;

    public static int Prepare(ServerPaths paths)
    {
        var (code, output) = Run("sc.exe", "query " + ServiceName);
        if (code == 1060 || output.Contains("1060")) return 0;          // not a main PC: nothing to do

        Run("sc.exe", $"config {ServiceName} obj= \"{Account}\"");

        // If the server stops by itself, Windows starts it again (every time, not only the first three times)
        Run("sc.exe", $"failure {ServiceName} reset= 86400 actions= restart/10000/restart/10000/restart/60000");

        // The task that keeps the server running after an update and installs new versions by itself
        RegisterUpdater();

        // The server's own account may work in its data folder and in every shared company's folder
        Grant(paths.DataDir);
        var folders = Cheque.Data.SharedCompanies.List(paths.DataDir)
            .Select(c => c.Folder.TrimEnd('\\'))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            Grant(folder);
            // Other PCs (S-1-5-2 = connecting over the network) may read only the .nd files
            Run("icacls.exe", $"\"{folder}\" /deny *S-1-5-2:(OI)(IO)(RD)");
            Run("icacls.exe", $"\"{folder}\\*.nd\" /grant *S-1-5-2:(R)");
        }
        return 0;
    }

    // "Cheque System Updater": every 5 minutes, as the Windows system account (installing needs it)
    public static void RegisterUpdater()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "ChequeServer.exe");
        Run("schtasks.exe", $"/Create /TN \"{AutoUpdate.TaskName}\" /TR \"\\\"{exe}\\\" --auto-update\" " +
                            "/SC MINUTE /MO 5 /RU SYSTEM /RL HIGHEST /F");
    }

    private static void Grant(string folder)
        => Run("icacls.exe", $"\"{folder.TrimEnd('\\')}\" /grant \"{Account}\":(OI)(CI)M /T");

    internal static (int Code, string Output) Run(string exe, string args)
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
            p.WaitForExit(120_000);
            return (p.ExitCode, output);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
