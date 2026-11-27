namespace Cheque.App;
using System.IO;
using Cheque.Data;

public static class AppPaths
{
    // The program's own folder: logs, settings of this PC, the list of recent companies
    public static readonly string DataDir = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ChequeSystem");

    // ---------- the open company file (like an open QuickBooks company file) ----------

    public static CompanyInfo? Company { get; private set; }

    // True when the company file is on the main PC: everything goes through its Cheque System Server
    public static bool CompanyOnServer { get; private set; }

    public static string CompanyName => Company?.Name ?? "";

    public static void OpenLocal(CompanyInfo company)
    {
        Company = company;
        CompanyOnServer = false;
    }

    // id: the company's id on the server (from the .nd file); file: where the person opened it, e.g. \\MAINPC\...\C-Range.chq
    public static void OpenOnServer(string id, string name, string file)
    {
        Company = new CompanyInfo(id, name, file);
        CompanyOnServer = true;
    }

    public static void CloseCompany()
    {
        Company = null;
        CompanyOnServer = false;
    }

    private static CompanyInfo LocalCompany => Company is { } c && !CompanyOnServer
        ? c
        : throw new InvalidOperationException("The data of this company is not on this PC.");

    public static string DbFile => LocalCompany.DbFile;
    public static string KeyFile => LocalCompany.KeyFile;
    public static string BackupFolder => LocalCompany.BackupFolder;

    // Small notes this PC keeps about the open company (who signed in last ...). Never sent to the server.
    public static string NoteFile(string name)
    {
        var dir = CompanyFiles.NotesFolder(DataDir, Company!.Id);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    // The data is here but its key file is not: the program must never start a new setup over it (KeyFileRescue)
    public static bool KeyFileMissing => Company != null && !CompanyOnServer && !File.Exists(KeyFile) && File.Exists(DbFile);

    // Not used any more (the .nd file next to a shared company file says where the server is); kept for older screens
    public static string ServerLinkFile => Path.Combine(DataDir, "server-link.json");
}
