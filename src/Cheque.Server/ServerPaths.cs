namespace Cheque.Server;

// Where the server keeps its files: the same data folder the program uses on this PC
public sealed class ServerPaths
{
    public string DataDir { get; }

    public ServerPaths(string dataDir) => DataDir = dataDir;

    // Windows: C:\ProgramData\ChequeSystem. Mac: the signed-in user's ~/Library/Application Support/ChequeSystem,
    // the same folder the Mac program uses (on a Mac the server runs for that user, while they are signed in).
    public static ServerPaths Default() => new(OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ChequeSystem")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "ChequeSystem"));

    public string CertFile => Path.Combine(DataDir, "server-cert.bin");      // the server's identity (encrypted)
    public string InfoFile => Path.Combine(DataDir, "server-info.json");     // port + pairing code, shown by the app
    public string PortFile => Path.Combine(DataDir, "server-port.txt");      // optional: another port than 48620
    public string LogFile => Path.Combine(DataDir, "logs", "server.log");

    // The company files the Admin shared from this PC (like QuickBooks Database Server Manager's scanned folders)
    public List<Cheque.Data.CompanyInfo> Companies() => Cheque.Data.SharedCompanies.List(DataDir);
    public Cheque.Data.CompanyInfo? Company(string? id) => Cheque.Data.SharedCompanies.Find(DataDir, id);

    public bool IsSetUp => Companies().Count > 0;
}

public static class ServerLog
{
    private static readonly object Gate = new();
    private static string? _file;

    public static void Init(ServerPaths paths) => _file = paths.LogFile;

    public static void Write(string text)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}";
        Console.WriteLine(line);
        if (_file == null) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.AppendAllText(_file, line + Environment.NewLine);
            }
        }
        catch { /* the log is a help only */ }
    }
}
