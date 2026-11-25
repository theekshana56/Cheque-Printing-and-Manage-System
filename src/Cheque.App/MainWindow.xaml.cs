using System.Windows;
using System.Windows.Controls;
using Cheque.Data;

namespace Cheque.App;

public partial class MainWindow : Window
{
    public bool SignedOut { get; private set; }

    public MainWindow()
    {
        InitializeComponent();

        var isAdmin = Session.Role == "admin";
        UserText.Text = "Signed in as " + (isAdmin ? "Admin" : "Accountant");
        NavActivity.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;

        Navigate("home");
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageHost == null) return;      // fires once while the window is being built
        Navigate((string)((RadioButton)sender).Tag);
    }

    private void Navigate(string key)
    {
        PageHost.Content = key switch
        {
            "payees" => new PayeesPage(),
            "home" => new HomePage(),
            "banks" => new BankAccountsPage(),
            "cheques" => new ChequesPage(),
            "activity" when Session.Role == "admin" => new ActivityLogPage(),
            "activity" => new PlaceholderPage("Not available", "Only the Admin can view the activity log."),
            "reports" when Session.Role == "admin" => new ReportsPage(),
            "settings" when Session.Role == "admin" => new SettingsPage(),
            "reports" or "settings" => new PlaceholderPage("Not available", "Only the Admin can use this page."),
            "backup" => new BackupPage(),
            _ => new PlaceholderPage("Welcome", "Choose something from the menu on the left.")
        };
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        new ChangePasswordWindow { Owner = this }.ShowDialog();
    }

    private void SignOut_Click(object sender, RoutedEventArgs e)
    {
        try { DatabaseSetup.Audit(AppPaths.DbFile, Session.KeyHex, Session.UserName, "LOGOUT"); }
        catch { /* signing out must always work */ }

        SignedOut = true;
        Close();
    }
}