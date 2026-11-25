namespace Cheque.App;
using System.IO;

public static class AppPaths
{
    public static readonly string DataDir = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ChequeSystem");

    public static string DbFile => Path.Combine(DataDir, "cheque.db");
    public static string KeyFile => Path.Combine(DataDir, "cheque.keys");
    public static bool IsFirstRun => !File.Exists(KeyFile);
}