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

    private static void Grant(string folder)
        => Run("icacls.exe", $"\"{folder.TrimEnd('\\')}\" /grant \"{Account}\":(OI)(CI)M /T");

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
            p.WaitForExit(120_000);
            return (p.ExitCode, output);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
