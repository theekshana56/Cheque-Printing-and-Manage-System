using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.App;

// The Admin adds accountants, gives temporary passwords and removes people who have left
public partial class UsersPage : UserControl
{
    public UsersPage() { InitializeComponent(); }

    private void Page_Loaded(object sender, RoutedEventArgs e) => Reload();

    private void Reload()
    {
        try { UserGrid.ItemsSource = KeyVault.ListUsers(AppPaths.KeyFile); }
        catch (Exception ex) { Say("Could not read the users: " + ex.Message, true); }
    }

    private void Say(string text, bool error)
    {
        MessageText.Text = text;
        MessageText.Foreground = new SolidColorBrush(error ? Color.FromRgb(0xB4, 0x23, 0x18) : Color.FromRgb(0x02, 0x7A, 0x48));
        MessageText.Visibility = Visibility.Visible;
    }

    // Written to the activity log by the Admin who did it
    internal static void Audit(string action, string details)
    {
        using var conn = AppDb.Open();
        new AuditWriter(conn).Write(Session.UserName, action, details);
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var win = new UserEditWindow(null) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() != true) return;
        Reload();
        Say($"{win.Result} was added. Give them their sign-in name and the temporary password; they choose their own at the first sign-in.", false);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UserAccount user || user.IsAdmin) return;
        var win = new UserEditWindow(user) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() != true) return;
        Reload();
        Say($"{user.DisplayName} has a new temporary password. They choose their own at the next sign-in.", false);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UserAccount user || user.IsAdmin) return;

        var answer = MessageBox.Show(
            $"Remove {user.DisplayName} ({user.Name})?\n\nThey will no longer be able to sign in. Everything they did stays in " +
            "the activity log under their name. This is recorded and highlighted for the Admin.",
            "Remove user", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            KeyVault.RemoveUser(AppPaths.KeyFile, user.Name);
            Audit("USER_REMOVED", $"{user.DisplayName} ({user.Name})");
            Reload();
            Say($"{user.DisplayName} was removed.", false);
        }
        catch (Exception ex) { Say(ex.Message, true); }
    }
}
