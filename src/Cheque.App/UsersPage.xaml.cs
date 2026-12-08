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
    public UserRow(UserAccount account, UserProfile? profile, string roleName)
    {
        Account = account;
        RoleText = account.IsAdmin ? "Admin" : roleName;
        JobTitle = profile?.JobTitle;
        Email = profile?.Email;
        Phone = profile?.Phone;
        Photo = PhotoHelper.ToImage(profile?.Photo);
        (AvatarBack, AvatarFore) = Avatar.Colours(account.Name);
    }

    public UserAccount Account { get; }
    public string Name => Account.Name;
    public string DisplayName => Account.DisplayName;
    public string RoleText { get; }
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

    private List<UserRole> _roles = new();
    private Dictionary<string, long> _members = new(StringComparer.OrdinalIgnoreCase);

    private string RoleOf(UserAccount u)
        => _members.TryGetValue(u.Name, out var id) ? _roles.FirstOrDefault(r => r.Id == id)?.Name ?? UserRole.AccountantName
                                                   : UserRole.AccountantName;

    private void Page_Loaded(object sender, RoutedEventArgs e) => Reload();

    private void Reload()
    {
        try
        {
            var users = Accounts.ListAll();
            Dictionary<string, UserProfile> profiles;
            try { profiles = AppDb.Profiles().All(); }
            catch { profiles = new(); }        // the list still shows, without photos
            try
            {
                var roles = AppDb.Roles();
                roles.EnsureMembers(users.Where(u => !u.IsAdmin).Select(u => u.Name));   // everyone has a saved role
                _roles = roles.List();
                _members = roles.Members();
            }
            catch { _roles = new(); _members = new(StringComparer.OrdinalIgnoreCase); }   // an older main PC: everyone is an Accountant
            var rows = users.Select(u => new UserRow(u, profiles.GetValueOrDefault(u.Name), RoleOf(u))).ToList();
            UserGrid.ItemsSource = rows;
            UserCountText.Text = rows.Count.ToString();
            RoleCountText.Text = (_roles.Count + 1).ToString();     // the roles, plus the Admin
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
        Say($"The details of {Accounts.Find(user.Name)?.DisplayName ?? user.DisplayName} were saved.", false);
    }

    // The "..." at the end of a row: everything that can be done to this user
    private void RowMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not UserRow row) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string header, string tip, RoutedEventHandler action, string glyph, bool danger = false)
        {
            var item = new MenuItem
            {
                Header = header, ToolTip = tip,
                Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14 }
            };
            if (danger) item.Foreground = (Brush)FindResource("DangerBrush");
            item.Click += (_, args) => action(button, args);
            menu.Items.Add(item);
        }
        Add("Edit details", "Name, photo, job title and contact details", Edit_Click, "\uE70F");
        if (!row.IsAdmin)
        {
            Add("Change role…", "Choose what this person may do", ChangeRole_Click, "\uE716");
            Add("Temporary password", "Give a new temporary password (for a forgotten password)", Reset_Click, "\uE8D7");
            menu.Items.Add(new Separator());
            Add("Remove user", "They will no longer be able to sign in", Remove_Click, "\uE74D", danger: true);
        }
        menu.IsOpen = true;
    }

    // ===== User roles =====

    private void Roles_Click(object sender, RoutedEventArgs e)
    {
        new RolesWindow { Owner = Window.GetWindow(this) }.ShowDialog();
        Reload();
    }

    // A small menu of the roles; the user's own role is ticked
    private void ChangeRole_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || button.DataContext is not UserRow { Account: var user } || user.IsAdmin) return;
        if (_roles.Count == 0)
        {
            Say("Roles are not available yet. Update the main PC to this version first.", true);
            return;
        }
        var current = RoleOf(user);
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var role in _roles)
        {
            var item = new MenuItem
            {
                Header = role.Name + "   (" + (role.Permissions.Count == 0 ? "can only look" : role.Summary) + ")",
                IsCheckable = false,
                IsChecked = string.Equals(role.Name, current, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) =>
            {
                try
                {
                    AppDb.Roles().Assign(user.Name, user.DisplayName, role.Id);
                    Reload();
                    Say($"{user.DisplayName} now has the role {role.Name}. It applies from their next sign-in.", false);
                }
                catch (Exception ex) { Say(ex.Message, true); }
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var manage = new MenuItem { Header = "Make or change roles…" };
        manage.Click += (_, _) => Roles_Click(sender, e);
        menu.Items.Add(manage);
        menu.IsOpen = true;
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
            Accounts.Remove(user.Name);
            Audit("USER_REMOVED", $"{user.DisplayName} ({user.Name})");
            try { AppDb.Roles().Forget(user.Name); } catch { /* the role goes with the user; nothing else depends on it */ }
            try { AppDb.Profiles().Delete(user.Name); } catch { /* the profile is only extra details */ }
            Reload();
            Say($"{user.DisplayName} was removed.", false);
        }
        catch (Exception ex) { Say(ex.Message, true); }
    }
}
