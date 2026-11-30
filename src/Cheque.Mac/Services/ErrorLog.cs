namespace Cheque.Mac;

// Unexpected errors are written here, so they can be looked at later (and sent to C-Range)
public static class ErrorLog
{
    public static string FilePath => Path.Combine(MacPaths.DataDir, "logs", "errors.log");

    public static void Write(string where, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {where}  {Environment.UserName}@{Environment.MachineName}" +
                                         $"{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* the log is a help only */ }
    }
}
