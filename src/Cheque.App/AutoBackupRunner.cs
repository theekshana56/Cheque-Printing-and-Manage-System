using System;
using System.IO;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// Called once when someone signs out or closes the program (also after an automatic sign-out)
public static class AutoBackupRunner
{
    // Where automatic backups go unless the Admin chooses another folder
    public static string DefaultFolder => AppPaths.BackupFolder;     // next to the company file ("C-Range backups")

    public static AutoBackupService Service() => new(AppDb.Open, Session.UserName, DefaultFolder);

    public static void AfterSession()
    {
        if (Session.MasterKey == null) return;      // nobody was signed in

        try
        {
            var service = Service();
            if (!service.IsDue(DateTime.Now)) return;

            var backup = new BackupService(AppPaths.DbFile, AppPaths.KeyFile, Session.KeyHex, Session.UserName);
            var window = new BackupProgressWindow(() => service.Run(backup, DateTime.Now));
            window.ShowDialog();

            if (window.Result?.Problem is string problem) Report(problem);
        }
        catch (Exception ex)
        {
            Report("The automatic backup could not start: " + ex.Message);
        }
    }

    // A problem is kept in the Notifications list, so it is seen at the next sign-in
    private static void Report(string problem)
    {
        try
        {
            AppDb.Notifications().Add(NotificationKinds.System, "backup|" + DateTime.UtcNow.Ticks,
                                      "Automatic backup problem", problem + " Make a backup by hand from the Backup page.");
        }
        catch { /* the window already said it */ }
        try { AppDb.Email().QueueBackupWarning("The automatic backup did not work: " + problem, null); }   // sent at the next sign-in
        catch { }
        try
        {
            var log = Path.Combine(AppPaths.DataDir, "logs", "errors.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  automatic backup  {problem}{Environment.NewLine}");
        }
        catch { }
    }
}
