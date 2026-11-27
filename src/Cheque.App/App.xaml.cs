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

        // Data from versions with one company per PC moves into its own company folder (once)
        try { CompanyStore.MigrateLegacy(AppPaths.DataDir); }
        catch (Exception ex)
        {
            LogError("moving the company data", ex);
            MessageBox.Show("The program could not prepare your data: " + ex.Message +
                            "\n\nClose every other copy of the Cheque System on this PC and open it again. Your data is safe.",
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }
        ServerConnection.Init();            // the main PC's server, when this PC uses companies kept there

        // Like QuickBooks: the company used last opens by itself; otherwise "Open a company"
        var choose = !OpenLastCompany();
        while (true)
        {
            var signedIn = false;
            if (choose)
            {
                AppPaths.CloseCompany();
                var picker = new OpenCompanyWindow();
                if (picker.ShowDialog() != true) break;

                if (picker.CreateNew)
                {
                    // A new company: its own folder, its own Admin and password
                    var company = CompanyStore.Create(AppPaths.DataDir, "New company");
                    AppPaths.OpenLocal(company);
                    var setup = new FirstRunWindow();
                    signedIn = setup.ShowDialog() == true;
                    CompanyStore.DeleteIfEmpty(company);        // cancelled: nothing left behind
                    if (!signedIn) continue;                   // back to "Open a company"
                    AppPaths.OpenLocal(CompanyStore.Find(AppPaths.DataDir, company.Id) ?? company);
                }
                else if (picker.Chosen is { } c)
                {
                    if (c.OnServer) AppPaths.OpenOnServer(c.Id, c.Name);
                    else if (CompanyStore.Find(AppPaths.DataDir, c.Id) is { } local) AppPaths.OpenLocal(local);
                    else continue;
                }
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
                    if (login.ReopenRequested) continue;                               // server address changed or "try again"
                    break;
                }
            }

            RememberCompanyName();
            RecentCompanies.Touch(AppPaths.Company!.Id, AppPaths.CompanyName, AppPaths.CompanyOnServer);

            var main = new MainWindow();
            MainWindow = main;
            main.ShowDialog();

            AutoBackupRunner.AfterSession();     // QuickBooks-style: a backup by itself at sign-out or close
            Session.Clear();
            if (!main.SignedOut) break;     // window closed with the X: quit
        }

        Shutdown();
    }

    // The company used last on this PC, if it is still there. Also: the only company on a PC that has nothing else.
    private static bool OpenLastCompany()
    {
        var last = RecentCompanies.Last();
        if (last != null)
        {
            if (!last.OnServer && CompanyStore.Find(AppPaths.DataDir, last.Id) is { } local)
            {
                AppPaths.OpenLocal(local);
                return true;
            }
            if (last.OnServer && ServerConnection.HasServer)
            {
                AppPaths.OpenOnServer(last.Id, last.Name);
                return true;
            }
        }

        var companies = CompanyStore.List(AppPaths.DataDir);
        if (companies.Count == 1 && !ServerConnection.HasServer)
        {
            AppPaths.OpenLocal(companies[0]);
            return true;
        }
        return false;
    }

    // "Open a company" shows the name from the company's own settings
    private static void RememberCompanyName()
    {
        try
        {
            var name = new SettingsService(AppDb.Open, Session.UserName).CompanyName();
            if (string.IsNullOrWhiteSpace(name) || name == AppPaths.CompanyName) return;
            if (AppPaths.CompanyOnServer) AppPaths.OpenOnServer(AppPaths.Company!.Id, name);
            else
            {
                CompanyStore.SetName(AppPaths.CompanyDir, name);
                AppPaths.OpenLocal(CompanyStore.Find(AppPaths.DataDir, AppPaths.Company!.Id) ?? AppPaths.Company);
            }
        }
        catch { /* the old name stays */ }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Session.Clear();
        base.OnExit(e);
    }
}