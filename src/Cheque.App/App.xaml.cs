using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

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
        ServerConnection.Init();            // a PC connected to the shared server works on the server's data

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

        while (true)
        {
            // The data is here but its key file is missing: help put it back, never start a new setup over it
            if (AppPaths.KeyFileMissing && !KeyFileRescue.Run()) break;

            // The very first start: keep the data on this PC, or connect to the main PC's server
            if (AppPaths.IsFirstRun)
            {
                var choice = new StartChoiceWindow();
                if (choice.ShowDialog() != true) break;
                if (choice.Connect)
                {
                    if (new ConnectServerWindow().ShowDialog() == true) ServerConnection.Init();
                    continue;                // back to the choice, or on to the sign-in screen
                }
            }

            Window gate = AppPaths.IsFirstRun ? new FirstRunWindow() : new LoginWindow();
            if (gate.ShowDialog() != true)
            {
                if (gate is LoginWindow { ReopenRequested: true }) continue;     // server address changed or "try again"
                break;
            }

            var main = new MainWindow();
            MainWindow = main;
            main.ShowDialog();

            AutoBackupRunner.AfterSession();     // QuickBooks-style: a backup by itself at sign-out or close
            Session.Clear();
            if (!main.SignedOut) break;     // window closed with the X: quit
        }

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Session.Clear();
        base.OnExit(e);
    }
}