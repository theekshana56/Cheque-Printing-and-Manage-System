namespace Cheque.App;
using System.IO;
using Cheque.Data;

public static class AppPaths
{
    public static readonly string DataDir = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ChequeSystem");

    // ---------- the open company (like an open QuickBooks company file) ----------

    public static CompanyInfo? Company { get; private set; }

    // True when the open company's data is on the main PC (the Cheque System Server), not on this PC
    public static bool CompanyOnServer { get; private set; }

    public static string CompanyName => Company?.Name ?? "";

    public static void OpenLocal(CompanyInfo company)
    {
        Company = company;
        CompanyOnServer = false;
    }

    public static void OpenOnServer(string id, string name)
    {
        Company = new CompanyInfo(id, name, "");
        CompanyOnServer = true;
    }

    public static void CloseCompany()
    {
        Company = null;
        CompanyOnServer = false;
    }

    // The open company's own folder on this PC: its database, users, backups
    public static string CompanyDir => Company is { Folder.Length: > 0 } c && !CompanyOnServer
        ? c.Folder
        : throw new InvalidOperationException("The data of this company is not on this PC.");

    public static string DbFile => Path.Combine(CompanyDir, "cheque.db");
    public static string KeyFile => Path.Combine(CompanyDir, "cheque.keys");

    // Small notes this PC keeps about the open company (who signed in last ...). For a company on the
    // server they are kept on this PC, never sent to the server.
    public static string NoteFile(string name)
    {
        var dir = CompanyOnServer
            ? Path.Combine(DataDir, "server-companies", Company!.Id)
            : CompanyDir;
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    // The data is here but its key file is not: the program must never start a new setup over it (KeyFileRescue)
    public static bool KeyFileMissing => Company != null && !CompanyOnServer && !File.Exists(KeyFile) && File.Exists(DbFile);

    // ---------- the company server ----------

    // Where the main PC's server is, on a PC that uses companies kept there
    public static string ServerLinkFile => Path.Combine(DataDir, "server-link.json");
}
