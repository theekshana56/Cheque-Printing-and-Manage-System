using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Cheque.Data;

namespace Cheque.App;

public partial class App : Application
{
    // Where unexpected errors are written, so they can be looked at later
    private static string ErrorLog => Path.Combine(AppPaths.DataDir, "logs", "errors.log");

    private static void LogError(string where, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ErrorLog)!);
            File.AppendAllText(ErrorLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {where}  {Environment.UserName}@{Environment.MachineName}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* the log is a help only */ }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        // Table columns: widths are set in each table (fixed for short values, shared for names), see Theme.xaml
        Directory.CreateDirectory(AppPaths.DataDir);

        // A mistake in one screen must not close the whole program and lose what the person was doing
        DispatcherUnhandledException += (_, args) =>
        {
            // The server ended this sign-in (quiet too long, password reset by the Admin, server restarted)
            if (args.Exception is Cheque.Data.Remote.ServerSignedOutException)
            {
                args.Handled = true;
                MessageBox.Show("Your sign-in on the Cheque System Server has ended. Please sign in again.",
                                "Cheque System", MessageBoxButton.OK, MessageBoxImage.Information);
                (Current.MainWindow as Cheque.App.MainWindow)?.EndBecauseSignedOut();
                return;
            }
            // The server could not be reached: say so plainly, nothing was half-saved
            if (args.Exception is Cheque.Data.Remote.ServerUnavailableException lost)
            {
                args.Handled = true;
                MessageBox.Show(lost.Message + "\n\nNothing was half-saved. Try again when the connection is back.",
                                "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            LogError("screen", args.Exception);
            MessageBox.Show("Something went wrong: " + args.Exception.Message +
                            "\n\nYour data is safe. Please try again. If it keeps happening, send this file to C-Range:\n" + ErrorLog,
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogError("program", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError("background", args.Exception);
            args.SetObserved();
        };

        // Data from older versions becomes company files (once)
        var moveProblems = new List<string>();
        try
        {
            foreach (var file in CompanyFiles.MigrateOldLayouts(AppPaths.DataDir, moveProblems)) RecentCompanies.Touch(file);
        }
        catch (Exception ex) { moveProblems.Add(ex.Message); }
        if (moveProblems.Count > 0)
        {
            // The program still opens; a company that could not be moved stays where it was, untouched
            LogError("turning the data into company files", new IOException(string.Join(Environment.NewLine, moveProblems)));
            MessageBox.Show("Some companies could not be turned into company files yet. Their data is safe and unchanged.\n\n" +
                            string.Join("\n\n", moveProblems) +
                            "\n\nClose every other copy of the Cheque System (and stop sharing on this PC, if it is on), then open the program again.",
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // A company file double-clicked in File Explorer opens directly; otherwise the one used last (like QuickBooks)
        string? problem = null;
        var choose = true;
        var fileArg = e.Args.FirstOrDefault(a => a.EndsWith(CompanyFiles.Extension, StringComparison.OrdinalIgnoreCase));
        var startWith = fileArg ?? RecentCompanies.Last()?.File;
        if (startWith != null)
        {
            try
            {
                CompanyOpener.Open(startWith);
                choose = false;
            }
            catch (Exception ex) { problem = ex.Message; }
        }

        while (true)
        {
            var signedIn = false;
            if (choose)
            {
                AppPaths.CloseCompany();
                var picker = new OpenCompanyWindow(problem);
                problem = null;
                if (picker.ShowDialog() != true) break;

                if (picker.NewCompanyFile is { } newFile)
                {
                    // A new company file: its own Admin and password
                    var company = CompanyFiles.FromFile(newFile);
                    ServerConnection.Disconnect();
                    AppPaths.OpenLocal(company);
                    var setup = new FirstRunWindow();
                    setup.CompanyBox.Text = company.Name;
                    signedIn = setup.ShowDialog() == true;
                    if (CompanyFiles.Exists(company)) RecentCompanies.Touch(company.File);
                    if (!signedIn) continue;                   // cancelled (nothing left behind) or a backup was restored
                }
                // otherwise the window already opened the chosen company file
            }
            choose = false;

            if (!signedIn)
            {
                // The data is here but its key file is missing: help put it back, never start a new setup over it
                if (AppPaths.KeyFileMissing && !KeyFileRescue.Run()) { choose = true; continue; }

                var login = new LoginWindow();
                if (login.ShowDialog() != true)
                {
                    if (login.ChangeCompanyRequested) { choose = true; continue; }     // "Open another company"
                    if (login.ReopenRequested) continue;                               // "try again"
                    break;
                }
            }

            RecentCompanies.Touch(AppPaths.Company!.File);

            var main = new MainWindow();
            MainWindow = main;
            main.ShowDialog();

            AutoBackupRunner.AfterSession();     // QuickBooks-style: a backup by itself at sign-out or close
            Session.Clear();
            if (!main.SignedOut) break;     // window closed with the X: quit
        }

        ServerConnection.Disconnect();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Session.Clear();
        base.OnExit(e);
    }
}