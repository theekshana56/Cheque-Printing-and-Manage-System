using Cheque.Data;
using Cheque.Mac.Views;

namespace Cheque.Mac;

// What happens from the moment the program starts until it closes (like App.OnStartup in the Windows version):
// open a company file, set it up or sign in, work in the main window, sign out, and so on.
public static class StartFlow
{
    public static async Task RunAsync(string[] args)
    {
        Directory.CreateDirectory(MacPaths.DataDir);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write("program", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { ErrorLog.Write("background", e.Exception); e.SetObserved(); };

        // A company file given when starting (later: double-clicked in Finder), otherwise the one used last
        string? problem = null;
        var choose = true;
        var startWith = args.FirstOrDefault(a => a.EndsWith(CompanyFiles.Extension, StringComparison.OrdinalIgnoreCase))
                        ?? RecentCompanies.Last()?.File;
        if (startWith != null)
        {
            try
            {
                await CompanyOpener.OpenAsync(startWith, null);
                choose = false;
            }
            catch (Exception ex) { problem = ex.Message; }
        }

        while (true)
        {
            var signedIn = false;
            if (choose)
            {
                MacPaths.CloseCompany();
                var picker = new OpenCompanyWindow(problem);
                problem = null;
                await Ui.ShowAsync(picker);
                if (!picker.Ok) break;

                if (picker.NewCompanyFile is { } newFile)
                {
                    // A new company file: its own Admin and password
                    var company = CompanyFiles.FromFile(newFile);
                    MacPaths.OpenLocal(company);
                    var setup = new SetupWindow(company.Name);
                    await Ui.ShowAsync(setup);
                    signedIn = setup.Ok;
                    if (CompanyFiles.Exists(company)) RecentCompanies.Touch(company.File);
                    if (!signedIn) continue;
                }
            }
            choose = false;

            if (!signedIn)
            {
                if (MacPaths.KeyFileMissing)
                {
                    await Dialogs.Warn(null,
                        "The key file of this company is missing:\n" + MacPaths.KeyFile +
                        "\n\nPut it back next to the company file (it is also inside every backup), then open the company again.");
                    choose = true;
                    continue;
                }

                var login = new LoginWindow();
                await Ui.ShowAsync(login);
                if (!login.Ok)
                {
                    if (login.ChangeCompanyRequested) { choose = true; continue; }
                    break;
                }
            }

            RecentCompanies.Touch(MacPaths.Company!.File);

            var main = new MainWindow();
            await Ui.ShowAsync(main);
            if (!main.Restored) await AutoBackup.AfterSessionAsync();     // a backup by itself at sign-out or close
            Session.Clear();
            if (main.Restored || !main.SignedOut) break;     // closed (or a backup was restored): quit
        }
        ServerConnection.Disconnect();
    }
}
