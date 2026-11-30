using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Cheque.Core;
using Cheque.Security;

namespace Cheque.Mac.Views;

// One line on the Users page: the sign-in account plus the profile (photo, job title, contact)
public class UserRow
{
    public UserRow(UserAccount account, UserProfile? profile)
    {
        Account = account;
        JobTitle = profile?.JobTitle;
        Email = profile?.Email;
        Phone = profile?.Phone;
        var photo = Mac.Avatar.ToBitmap(profile?.Photo);
        var (back, fore) = Mac.Avatar.Colours(account.Name);
        HasPhoto = photo != null;
        AvatarFill = photo != null ? new ImageBrush(photo) { Stretch = Stretch.UniformToFill } : new SolidColorBrush(back);
        AvatarFore = new SolidColorBrush(fore);
    }

    public UserAccount Account { get; }
    public string Name => Account.Name;
    public string DisplayName => Account.DisplayName;
    public string RoleText => Account.RoleText;
    public bool IsAdmin => Account.IsAdmin;
    public string? JobTitle { get; }
    public string? Email { get; }
    public string? Phone { get; }
    public IBrush AvatarFill { get; }
    public IBrush AvatarFore { get; }
    public bool HasPhoto { get; }
    public string Initials => Mac.Avatar.Initials(DisplayName);
    public bool HasJobTitle => !string.IsNullOrWhiteSpace(JobTitle);
    public string ContactText => string.Join("  ·  ", new[] { Email, Phone }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } t ? t : "\u2014";
    public string StatusText => Account.MustChange ? "Must choose a password" : "Active";
}

// The Admin adds accountants, gives temporary passwords and removes people who have left
public partial class UsersView : UserControl
{
    public UsersView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Reload();
    }

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private void Reload()
    {
        try
        {
            var users = Accounts.ListAll();
            Dictionary<string, UserProfile> profiles;
            try { profiles = Db.Profiles().All(); }
            catch { profiles = new(); }           // the list still shows, without photos
            UserGrid.ItemsSource = users.Select(u => new UserRow(u, profiles.GetValueOrDefault(u.Name))).ToList();
        }
        catch (Exception ex) { Say("Could not read the users: " + ex.Message, true); }
    }

    private void Say(string text, bool error)
    {
        MessageText.Text = text;
        MessageText.Foreground = new SolidColorBrush(Color.Parse(error ? "#B42318" : "#027A48"));
        MessageText.IsVisible = true;
    }

    private async void Add_Click(object? sender, RoutedEventArgs e)
    {
        var win = new UserEditWindow(null);
        await win.ShowDialog(Owner);
        if (win.Result == null) return;
        Reload();
        Say($"{win.Result} was added. Give them their sign-in name and the temporary password; they choose their own at the first sign-in.", false);
    }

    private async void Edit_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is UserRow row) await EditUser(row.Account);
    }

    private async void Grid_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (e.Source is Control c && c.FindAncestorOfType<Button>(true) != null) return;
        if (UserGrid.SelectedItem is UserRow row) await EditUser(row.Account);
    }

    private async Task EditUser(UserAccount user)
    {
        var win = new ProfileWindow(user);
        await win.ShowDialog(Owner);
        if (!win.Saved) return;
        Reload();
        var now = Accounts.Find(user.Name);
        Say($"The details of {now?.DisplayName ?? user.DisplayName} were saved.", false);
    }

    private async void Reset_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not UserRow { Account: var user } || user.IsAdmin) return;
        var win = new UserEditWindow(user);
        await win.ShowDialog(Owner);
        if (win.Result == null) return;
        Reload();
        Say($"{user.DisplayName} has a new temporary password. They choose their own at the next sign-in.", false);
    }

    private async void Remove_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not UserRow { Account: var user } || user.IsAdmin) return;
        if (!await Dialogs.YesNo(Owner,
                $"Remove {user.DisplayName} ({user.Name})?\n\nThey will no longer be able to sign in. Everything they did stays in " +
                "the activity log under their name. This is recorded and highlighted for the Admin.", "Remove user", warning: true)) return;
        try
        {
            Accounts.Remove(user.Name);
            Db.Audit("USER_REMOVED", $"{user.DisplayName} ({user.Name})");
            try { Db.Profiles().Delete(user.Name); } catch { /* the profile is only extra details */ }
            Reload();
            Say($"{user.DisplayName} was removed.", false);
        }
        catch (Exception ex) { Say(ex.Message, true); }
    }
}
