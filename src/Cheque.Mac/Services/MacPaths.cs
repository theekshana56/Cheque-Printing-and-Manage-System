using Cheque.Data;

namespace Cheque.Mac;

// Where the Mac version keeps its own files, and which company file is open (like AppPaths in the Windows version)
public static class MacPaths
{
    // Mac: ~/Library/Application Support/ChequeSystem (the usual place for a Mac program's own files).
    // Windows (while developing): %LOCALAPPDATA%\ChequeSystem Mac, apart from the Windows version's own folder.
    public static readonly string DataDir = OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "ChequeSystem")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChequeSystem Mac");

    public static CompanyInfo? Company { get; private set; }

    // True when the company file is on the main PC: everything goes through its Cheque System Server
    public static bool CompanyOnServer { get; private set; }

    public static string CompanyName => Company?.Name ?? "";

    public static void OpenLocal(CompanyInfo company)
    {
        Company = company;
        CompanyOnServer = false;
    }

    // id: the company's id on the server (from the .nd file); file: where it was opened, e.g. /Volumes/Cheque Company Files/C-Range.chq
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

    private static CompanyInfo Open => Company is { } c && !CompanyOnServer
        ? c
        : Company == null
            ? throw new InvalidOperationException("No company is open.")
            : throw new InvalidOperationException("The data of this company is kept on the main PC, not on this Mac.");

    public static string DbFile => Open.DbFile;
    public static string KeyFile => Open.KeyFile;
    public static string BackupFolder => Open.BackupFolder;

    // Small notes this computer keeps about the open company (who signed in last ...)
    public static string NoteFile(string name)
    {
        var dir = CompanyFiles.NotesFolder(DataDir, (Company ?? throw new InvalidOperationException("No company is open.")).Id);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    // The data is here but its key file is not: never start a new setup over it
    public static bool KeyFileMissing => Company != null && !CompanyOnServer && !File.Exists(KeyFile) && File.Exists(DbFile);
}
