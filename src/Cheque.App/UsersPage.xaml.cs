using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cheque.Core;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.App;

// One line on the Users page: the sign-in account plus the profile (photo, job title, contact)
public class UserRow
{
    public UserRow(UserAccount account, UserProfile? profile)
    {
        Account = account;
        JobTitle = profile?.JobTitle;
        Email = profile?.Email;
        Phone = profile?.Phone;
        Photo = PhotoHelper.ToImage(profile?.Photo);
        (AvatarBack, AvatarFore) = Avatar.Colours(account.Name);
    }

    public UserAccount Account { get; }
    public string Name => Account.Name;
    public string DisplayName => Account.DisplayName;
    public string RoleText => Account.RoleText;
    public bool IsAdmin => Account.IsAdmin;
    public bool MustChange => Account.MustChange;

    public string? JobTitle { get; }
    public string? Email { get; }
    public string? Phone { get; }
    public ImageSource? Photo { get; }
    public bool HasPhoto => Photo != null;
    public bool HasJobTitle => !string.IsNullOrWhiteSpace(JobTitle);
    public string Initials => Avatar.Initials(DisplayName);
    public Brush AvatarBack { get; }
    public Brush AvatarFore { get; }
    public string EmailText => Email ?? (Phone == null ? "\u2014" : "");
}

// The Admin adds accountants, gives temporary passwords and removes people who have left
public partial class UsersPage : UserControl
{
    public UsersPage() { InitializeComponent(); }

    private void Page_Loaded(object sender, RoutedEventArgs e) => Reload();

    private void Reload()
    {
        try
        {
            var users = KeyVault.ListUsers(AppPaths.KeyFile);
            Dictionary<string, UserProfile> profiles;
            try { profiles = AppDb.Profiles().All(); }
            catch { profiles = new(); }        // the list still shows, without photos
            UserGrid.ItemsSource = users.Select(u => new UserRow(u, profiles.GetValueOrDefault(u.Name))).ToList();
        }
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

    // Edit anyone's name, photo, job title and contact details (the Admin's own too)
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is UserRow row) EditUser(row.Account);
    }

    private void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase) return;
        if (UserGrid.SelectedItem is UserRow row) EditUser(row.Account);
    }

    private void EditUser(UserAccount user)
    {
        var win = new ProfileWindow(user) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() != true) return;
        Reload();
        Say($"The details of {KeyVault.FindUser(AppPaths.KeyFile, user.Name)?.DisplayName ?? user.DisplayName} were saved.", false);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UserRow { Account: var user } || user.IsAdmin) return;
        var win = new UserEditWindow(user) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() != true) return;
        Reload();
        Say($"{user.DisplayName} has a new temporary password. They choose their own at the next sign-in.", false);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UserRow { Account: var user } || user.IsAdmin) return;

        var answer = MessageBox.Show(
            $"Remove {user.DisplayName} ({user.Name})?\n\nThey will no longer be able to sign in. Everything they did stays in " +
            "the activity log under their name. This is recorded and highlighted for the Admin.",
            "Remove user", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            KeyVault.RemoveUser(AppPaths.KeyFile, user.Name);
            Audit("USER_REMOVED", $"{user.DisplayName} ({user.Name})");
            try { AppDb.Profiles().Delete(user.Name); } catch { /* the profile is only extra details */ }
            Reload();
            Say($"{user.DisplayName} was removed.", false);
        }
        catch (Exception ex) { Say(ex.Message, true); }
    }
}
