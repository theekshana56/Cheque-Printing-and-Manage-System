using Cheque.Core;
using Cheque.Data;
using Cheque.Mac.Views;

namespace Cheque.Mac;

// Like QuickBooks: a backup by itself when someone signs out or closes the program (the same settings as Windows)
public static class AutoBackup
{
    // Where automatic backups go unless the Admin chooses another folder: next to the company file
    public static string DefaultFolder => MacPaths.BackupFolder;

    public static AutoBackupService Service() => new(Db.Open, Session.UserName, DefaultFolder);

    // A folder chosen on a Windows PC (C:\..., \\server\...) means nothing on a Mac
    public static bool UsableHere(string? folder)
        => !string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder) &&
           (OperatingSystem.IsWindows() || !folder.Contains('\\'));

    public static async Task AfterSessionAsync()
    {
        if (Session.MasterKey == null) return;              // nobody was signed in
        try
        {
            var service = Service();
            var s = service.Load();
            if (!s.On) return;
            if (!UsableHere(s.Folder) || (s.CopyFolder != null && !UsableHere(s.CopyFolder)))
            {
                if (service.IsDue(DateTime.Now))
                    Report("The backup folder was chosen on a Windows PC, so this Mac cannot use it. " +
                           "Open Backup and choose a folder on this Mac.");
                return;
            }
            if (!service.IsDue(DateTime.Now)) return;

            var backup = new BackupService(MacPaths.DbFile, MacPaths.KeyFile, Session.KeyHex, Session.UserName);
            var window = new BackupProgressWindow(() => service.Run(backup, DateTime.Now));
            await Ui.ShowAsync(window);
            if (window.Result?.Problem is string problem) Report(problem);
        }
        catch (Exception ex) { Report("The automatic backup could not start: " + ex.Message); }
    }

    // A problem is kept in Notifications, so it is seen at the next sign-in
    private static void Report(string problem)
    {
        try
        {
            Db.Notifications().Add(NotificationKinds.System, "backup|" + DateTime.UtcNow.Ticks,
                                   "Automatic backup problem", problem + " Make a backup by hand from the Backup page.");
        }
        catch { /* the window already said it */ }
        ErrorLog.Write("automatic backup", new Exception(problem));
    }
}
