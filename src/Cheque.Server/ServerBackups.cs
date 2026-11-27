using System.Security.Cryptography;
using Cheque.Data;

namespace Cheque.Server;

// The automatic backup, as on a single PC: when someone signs out (or their PC goes quiet), and only when it is
// due by the Admin's backup settings. It is made here on the main PC, into its usual backup folder.
public static class ServerBackups
{
    private static int _running;

    public static void AfterSession(ServerPaths paths, Ticket ticket)
    {
        // The ticket's key is wiped as soon as this returns, so the backup works on its own copy
        var master = (byte[])ticket.Master.Clone();
        var user = ticket.User;
        var company = ticket.Company;

        Task.Run(() =>
        {
            if (Interlocked.Exchange(ref _running, 1) == 1) { CryptographicOperations.ZeroMemory(master); return; }
            try
            {
                var keyHex = Convert.ToHexString(master);
                var factory = new DbConnectionFactory(company.DbFile);
                var service = new AutoBackupService(() => factory.Open(keyHex), user, company.BackupFolder);
                if (!service.IsDue(DateTime.Now)) return;

                var result = service.Run(new BackupService(company.DbFile, company.KeyFile, keyHex, user), DateTime.Now);
                ServerLog.Write(result.Problem == null
                    ? $"Automatic backup of {company.Name} made after {user} signed out."
                    : $"Automatic backup problem ({company.Name}): {result.Problem}");
            }
            catch (Exception ex) { ServerLog.Write("Automatic backup failed: " + ex.Message); }
            finally
            {
                CryptographicOperations.ZeroMemory(master);
                Interlocked.Exchange(ref _running, 0);
            }
        });
    }
}
