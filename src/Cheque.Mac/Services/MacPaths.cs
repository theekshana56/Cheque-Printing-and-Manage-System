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

    public static string CompanyName => Company?.Name ?? "";

    public static void OpenLocal(CompanyInfo company) => Company = company;

    public static void CloseCompany() => Company = null;

    private static CompanyInfo Open => Company ?? throw new InvalidOperationException("No company is open.");

    public static string DbFile => Open.DbFile;
    public static string KeyFile => Open.KeyFile;
    public static string BackupFolder => Open.BackupFolder;

    // Small notes this computer keeps about the open company (who signed in last ...)
    public static string NoteFile(string name)
    {
        var dir = CompanyFiles.NotesFolder(DataDir, Open.Id);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    // The data is here but its key file is not: never start a new setup over it
    public static bool KeyFileMissing => Company != null && !File.Exists(KeyFile) && File.Exists(DbFile);
}
