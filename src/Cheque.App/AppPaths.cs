namespace Cheque.App;
using System.IO;

public static class AppPaths
{
    public static readonly string DataDir = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ChequeSystem");

    public static string DbFile => Path.Combine(DataDir, "cheque.db");
    public static string KeyFile => Path.Combine(DataDir, "cheque.keys");
    // A new setup only when there is no data at all. If the data is here but its key file is not,
    // the program must never start a new setup over it (KeyFileRescue handles that).
    // On a PC connected to the shared server: where the server is (the data is not on this PC)
    public static string ServerLinkFile => Path.Combine(DataDir, "server-link.json");
    public static bool IsConnected => File.Exists(ServerLinkFile);

    public static bool IsFirstRun => !IsConnected && !File.Exists(KeyFile) && !File.Exists(DbFile);
    public static bool KeyFileMissing => !IsConnected && !File.Exists(KeyFile) && File.Exists(DbFile);
}