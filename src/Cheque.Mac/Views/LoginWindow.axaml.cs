using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cheque.Data;
using Cheque.Data.Remote;
using Cheque.Security;

namespace Cheque.Mac.Views;

// Signing in to the open company (the same rules as the Windows version)
public partial class LoginWindow : Window
{
    private readonly DispatcherTimer _lockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private List<UserAccount> _users = new();
    private bool _busy;

    private static string LastUserFile => MacPaths.NoteFile("last_user.txt");

    public bool Ok { get; private set; }
    public bool ChangeCompanyRequested { get; private set; }

    public LoginWindow()
    {
        InitializeComponent();
        Title = $"{MacPaths.CompanyName} - Sign in";
        CompanyText.Text = $"Sign in to {MacPaths.CompanyName}.";
        VersionText.Text = "Version " + Ui.Version;
        _lockTimer.Tick += (_, _) => UpdateLock();
        if (ServerConnection.IsOn)
        {
            Title += $"  ·  data on {ServerConnection.ServerName}";
            WhereText.Text = $"Your data is encrypted and kept on the main PC ({ServerConnection.ServerName}).";
        }

        try
        {
            _users = Accounts.ListForSignIn();
            var accountants = _users.Where(u => !u.IsAdmin).ToList();
            UserCombo.ItemsSource = accountants;
            AccountantToggle.IsEnabled = accountants.Count > 0;

            // The person who signed in last is chosen
            var last = File.Exists(LastUserFile) ? File.ReadAllText(LastUserFile).Trim() : "";
            var lastUser = accountants.FirstOrDefault(u => u.Name == last);
            if (lastUser != null)
            {
                UserCombo.SelectedItem = lastUser;
                ChooseAccountant(true);
            }
            else
            {
                if (accountants.Count > 0) UserCombo.SelectedIndex = 0;
                ChooseAccountant(false);
            }
        }
        catch (Exception ex) { ShowError("Could not read the list of users: " + ex.Message); }

        Opened += (_, _) =>
        {
            PasswordBox.Focus();
            UpdateLock();
        };
    }

    private void ChooseAccountant(bool accountant)
    {
        AdminToggle.IsChecked = !accountant;
        AccountantToggle.IsChecked = accountant;
        AccountantPanel.IsVisible = accountant;
    }

    private void Admin_Click(object? sender, RoutedEventArgs e) => ChooseAccountant(false);
    private void Accountant_Click(object? sender, RoutedEventArgs e) => ChooseAccountant(true);

    private UserAccount? SelectedUser => AccountantToggle.IsChecked == true
        ? UserCombo.SelectedItem as UserAccount
        : _users.FirstOrDefault(u => u.IsAdmin);

    private void Show_Changed(object? sender, RoutedEventArgs e)
        => PasswordBox.PasswordChar = ShowBox.IsChecked == true ? '\0' : '●';

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void HideError() => ErrorBanner.IsVisible = false;

    private void SetBusy(bool busy)
    {
        _busy = busy;
        LoginButton.IsEnabled = !busy;
        LoginButton.Content = busy ? "Signing in…" : "Sign in";
        PasswordBox.IsEnabled = AdminToggle.IsEnabled = AccountantPanel.IsEnabled = !busy;
    }

    // A live countdown while sign-in is locked after wrong passwords
    private void UpdateLock()
    {
        var left = LoginGuard.SecondsLocked();
        if (left > 0)
        {
            ShowError($"Too many wrong attempts. You can try again in {left} s.");
            LoginButton.IsEnabled = false;
            if (!_lockTimer.IsEnabled) _lockTimer.Start();
        }
        else
        {
            if (_lockTimer.IsEnabled) { _lockTimer.Stop(); HideError(); }
            if (!_busy) LoginButton.IsEnabled = true;
        }
    }

    private async void Login_Click(object? sender, RoutedEventArgs e)
    {
        HideError();
        if (LoginGuard.SecondsLocked() > 0) { UpdateLock(); return; }
        if (SelectedUser is not UserAccount user) { ShowError("Choose who you are."); return; }

        var slot = user.Name;
        var password = PasswordBox.Text ?? "";
        if (password.Length == 0) { ShowError("Enter your password."); PasswordBox.Focus(); return; }

        if (ServerConnection.IsOn)
        {
            await LoginConnected(slot, password);
            return;
        }

        SetBusy(true);
        try
        {
            var keyFile = MacPaths.KeyFile;
            var master = await Task.Run(() => KeyVault.UnlockWithPassword(keyFile, slot, password));
            if (master == null)
            {
                LoginGuard.RecordFailure(slot);
                PasswordBox.Text = "";
                var left = 3 - LoginGuard.RecentFailures();
                ShowError(left > 0 ? $"Wrong password. {left} {(left == 1 ? "try" : "tries")} left before a short wait."
                                   : "Wrong password.");
                return;
            }

            // The same person must not be signed in on two computers at once
            var company = MacPaths.Company!;
            var busy = await Task.Run(() => LocalSignIn.Problem(company, slot));
            if (busy != null)
            {
                var refusedDb = MacPaths.DbFile;
                var keyHex = Convert.ToHexString(master);
                try
                {
                    await Task.Run(() => DatabaseSetup.Audit(refusedDb, keyHex, slot, "LOGIN_REFUSED",
                        $"on {Environment.MachineName}: already signed in on another computer"));
                }
                catch { /* the refusal stands even if it could not be written down */ }
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(master);
                PasswordBox.Text = "";
                ShowError(busy);
                return;
            }

            await Task.Run(() => KeyVault.SecureSlot(keyFile, slot, password, master));
            Session.Start(slot, user.Role, master, user.DisplayName);

            // First sign-in, or a temporary password from the Admin: choose your own now
            if (KeyVault.MustChangePassword(keyFile, slot))
            {
                var choose = new NewPasswordWindow();
                await choose.ShowDialog(this);
                if (choose.NewPassword is not { } newPassword)
                {
                    Session.Clear();
                    ShowError("You need to choose a new password to continue.");
                    return;
                }
                await Task.Run(() => KeyVault.SetPassword(keyFile, slot, newPassword, master));
            }

            var failed = LoginGuard.Pending().Select(f => (f.AtUtc.ToString("o"), f.User)).ToList();
            var dbFile = MacPaths.DbFile;
            await Task.Run(() => DatabaseSetup.OnLogin(dbFile, Session.KeyHex, slot, failed));
            await Task.Run(() => RestoreNote.ApplyAfterLogin(slot));
            LoginGuard.Clear();
            await File.WriteAllTextAsync(LastUserFile, slot);

            Ok = true;
            Close();
        }
        catch (Exception ex)
        {
            Session.Clear();
            ShowError("Could not open your data: " + ex.Message);
        }
        finally
        {
            if (!Ok)
            {
                SetBusy(false);
                UpdateLock();
                PasswordBox.Focus();
            }
        }
    }

    // On the main PC's server: it checks the password and counts wrong attempts for every computer
    private async Task LoginConnected(string slot, string password)
    {
        var client = ServerConnection.Client!;
        SetBusy(true);
        try
        {
            var problem = await Task.Run(() => ServerConnection.VersionProblem());
            if (problem != null) { ShowError(problem); return; }

            LoginReply reply;
            var companyId = MacPaths.Company!.Id;
            try { reply = await Task.Run(() => client.Login(companyId, slot, password)); }
            catch (ServerException ex) when (ex.Status == 401)
            {
                PasswordBox.Text = "";
                ShowError("Wrong password.");
                return;
            }

            Session.StartConnected(slot, reply.Role, reply.DisplayName, FieldCipher.FromFieldKey(Convert.FromBase64String(reply.FieldKey)));
            if (reply.MustChange)
            {
                var choose = new NewPasswordWindow();
                await choose.ShowDialog(this);
                if (choose.NewPassword is not { } newPassword)
                {
                    Session.Clear();
                    ShowError("You need to choose a new password to continue.");
                    return;
                }
                await Task.Run(() => client.NewPassword(newPassword));
            }

            await File.WriteAllTextAsync(LastUserFile, slot);
            Ok = true;
            Close();
        }
        catch (Exception ex)
        {
            Session.Clear();
            ShowError(ex is ServerException or ServerUnavailableException ? ex.Message : "Could not sign in: " + ex.Message);
        }
        finally
        {
            if (!Ok)
            {
                SetBusy(false);
                UpdateLock();
                PasswordBox.Focus();
            }
        }
    }

    private async void Forgot_Click(object? sender, RoutedEventArgs e)
    {
        if (ServerConnection.IsOn)
        {
            await Dialogs.Info(this,
                "This Mac uses the data on the main PC (" + ServerConnection.ServerName + ").\n\n" +
                "Accountants: ask the Admin for a temporary password (Users page).\n" +
                "Admin: reset your password with the recovery key on the main PC.",
                "Forgot password");
            return;
        }

        var preferred = AccountantToggle.IsChecked == true && UserCombo.SelectedItem is UserAccount u ? u.Name : "admin";
        var win = new ForgotPasswordWindow(preferred);
        await win.ShowDialog(this);
        if (!win.Done) return;
        ErrorBanner.IsVisible = false;
        UpdateLock();
        PasswordBox.Text = "";
        PasswordBox.Focus();
    }

    private void OtherCompany_Click(object? sender, RoutedEventArgs e)
    {
        ChangeCompanyRequested = true;
        Close();
    }
}
