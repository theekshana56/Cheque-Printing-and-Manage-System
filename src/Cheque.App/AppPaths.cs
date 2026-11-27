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
    public static bool IsFirstRun => !File.Exists(KeyFile) && !File.Exists(DbFile);
    public static bool KeyFileMissing => !File.Exists(KeyFile) && File.Exists(DbFile);
}