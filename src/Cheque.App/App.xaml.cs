using System.IO;
using System.Windows;

namespace Cheque.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Directory.CreateDirectory(AppPaths.DataDir);

        while (true)
        {
            Window gate = AppPaths.IsFirstRun ? new FirstRunWindow() : new LoginWindow();
            if (gate.ShowDialog() != true) break;

            var main = new MainWindow();
            MainWindow = main;
            main.ShowDialog();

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