using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.App;

public partial class LoginWindow : Window
{
    private readonly DispatcherTimer _lockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _busy;

    private static string LastUserFile => AppPaths.NoteFile("last_user.txt");

    public LoginWindow()
    {
        InitializeComponent();
        VersionText.Text = "Version " + UpdateService.CurrentVersion;
        _lockTimer.Tick += (_, _) => UpdateLock();

        // The name used last time is filled in, so the person just types their password. Everyone signs in the
        // same way - type the sign-in name; the account's own role decides what opens.
        try { if (File.Exists(LastUserFile)) UserInput.Text = File.ReadAllText(LastUserFile).Trim(); }
        catch { /* the remembered name is only a convenience */ }

        // Which company this is (each company has its own users and passwords)
        Title = $"{AppPaths.CompanyName} - Sign in";
        CompanyText.Text = $"Sign in to {AppPaths.CompanyName}.";
        if (ServerConnection.IsOn)
        {
            Title += $"  ·  data on {ServerConnection.ServerName}";
            WhereText.Text = $"Your data is encrypted and kept on the main PC ({ServerConnection.ServerName}).";
        }

        Loaded += (_, _) =>
        {
            if (string.IsNullOrEmpty(UserInput.Text)) UserInput.Focus(); else PasswordInput.FocusInput();
            UpdateLock();
        };
    }

    // True when this window closed so that it opens again (server address changed, or "try again")
    public bool ReopenRequested { get; private set; }

    // True when the person chose "Open another company"
    public bool ChangeCompanyRequested { get; private set; }

    private void OtherCompany_Click(object sender, RoutedEventArgs e)
    {
        ChangeCompanyRequested = true;
        DialogResult = false;
    }

    private void OfferServerFix()
    {
        var answer = MessageBox.Show(this,
            $"Could not reach the main PC ({ServerConnection.ServerName}).\n\n" +
            "Check that it is switched on and on the same network.\n\nTry again?",
            "Cheque System", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK) return;

        try { CompanyOpener.Open(AppPaths.Company!.File); } catch { /* the sign-in screen says so again */ }
        ReopenRequested = true;
        DialogResult = false;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void HideError() => ErrorBanner.Visibility = Visibility.Collapsed;

    // The sign-in name as it is stored: trimmed, lower case, spaces as dots (the same as when it was created)
    private static string CleanLoginName(string? raw) => (raw ?? "").Trim().ToLowerInvariant().Replace(' ', '.');

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        LoginButton.IsEnabled = !busy;
        LoginButton.Content = busy ? "Signing in…" : "Login";
        UserInput.IsEnabled = !busy;
        PasswordInput.IsEnabled = !busy;
    }

    // Shows a live countdown while sign-in is temporarily locked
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

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        HideError();
        if (LoginGuard.SecondsLocked() > 0) { UpdateLock(); return; }

        var slot = CleanLoginName(UserInput.Text);
        if (slot.Length == 0)
        {
            ShowError("Enter your sign-in name.");
            UserInput.Focus();
            return;
        }
        var password = PasswordInput.Password;
        if (password.Length == 0)
        {
            ShowError("Enter your password.");
            PasswordInput.FocusInput();
            return;
        }

        if (ServerConnection.IsOn)
        {
            await LoginConnected(slot, password);
            return;
        }

        SetBusy(true);
        try
        {
            var master = await Task.Run(() => KeyVault.UnlockWithPassword(AppPaths.KeyFile, slot, password));
            if (master == null)
            {
                LoginGuard.RecordFailure(slot);
                PasswordInput.Clear();
                var left = 3 - LoginGuard.RecentFailures();
                ShowError(left > 0
                    ? $"Wrong password. {left} {(left == 1 ? "try" : "tries")} left before a short wait."
                    : "Wrong password.");
                return;
            }

            // The same person must not be signed in on two computers at once
            var company = AppPaths.Company!;
            var busy = await Task.Run(() => Cheque.Data.LocalSignIn.Problem(company, slot));
            if (busy != null)
            {
                var dbFile = AppPaths.DbFile;
                var keyHex = Convert.ToHexString(master);
                try
                {
                    await Task.Run(() => DatabaseSetup.Audit(dbFile, keyHex, slot, "LOGIN_REFUSED",
                        $"on {Environment.MachineName}: already signed in on another computer"));
                }
                catch { /* the refusal stands even if it could not be written down */ }
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(master);
                PasswordInput.Clear();
                ShowError(busy);
                return;
            }

            // Older key files: seal this person's name and role into the encryption now (once)
            await Task.Run(() => KeyVault.SecureSlot(AppPaths.KeyFile, slot, password, master));

            // The role and display name come from the account itself
            var account = KeyVault.FindUser(AppPaths.KeyFile, slot);
            Session.Start(slot, account?.Role ?? KeyVault.AccountantRole, master, account?.DisplayName);

            if (KeyVault.MustChangePassword(AppPaths.KeyFile, slot))
            {
                Mouse.OverrideCursor = null;
                var nw = new NewPasswordWindow { Owner = this };
                if (nw.ShowDialog() != true)
                {
                    Session.Clear();
                    ShowError("You need to choose a new password to continue.");
                    return;
                }
                Mouse.OverrideCursor = Cursors.Wait;
                var newPassword = nw.NewPassword;
                await Task.Run(() => KeyVault.SetPassword(AppPaths.KeyFile, slot, newPassword, master));
            }

            var failed = LoginGuard.Pending().Select(f => (f.AtUtc.ToString("o"), f.User)).ToList();
            await Task.Run(() => DatabaseSetup.OnLogin(AppPaths.DbFile, Session.KeyHex, slot, failed));
            await Task.Run(() => RestoreNote.ApplyAfterLogin(slot));
            LoginGuard.Clear();
            File.WriteAllText(LastUserFile, slot);

            DialogResult = true;
        }
        catch (Exception ex)
        {
            Session.Clear();
            ShowError("Could not open your data: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
            UpdateLock();
            PasswordInput.FocusInput();
        }
    }

    // On a PC connected to the server: the password is checked by the server, which also counts wrong attempts
    private async Task LoginConnected(string slot, string password)
    {
        var client = ServerConnection.Client!;
        SetBusy(true);
        try
        {
            // This PC older than the main PC: the person signs in, but can only update this PC (nothing else opens)
            var (problem, pcOutdated) = await Task.Run(() => ServerConnection.VersionProblem());
            if (problem != null && !pcOutdated) { ShowError(problem); return; }

            Cheque.Data.Remote.LoginReply reply;
            var companyId = AppPaths.Company!.Id;
            try { reply = await Task.Run(() => client.Login(companyId, slot, password)); }
            catch (Cheque.Data.Remote.ServerException ex) when (ex.Status == 401)
            {
                PasswordInput.Clear();
                ShowError("Wrong password.");
                return;
            }

            Session.StartConnected(slot, reply.Role, reply.DisplayName,
                                   FieldCipher.FromFieldKey(Convert.FromBase64String(reply.FieldKey)));

            if (pcOutdated)
            {
                Mouse.OverrideCursor = null;
                new UpdateWindow(null, true, required: ServerConnection.ServerName) { Owner = this }.ShowDialog();
                // Closed without installing: signed out again, and this PC still cannot be used
                Session.Clear();
                try { await Task.Run(() => client.Logout()); } catch { /* the ticket ends by itself */ }
                PasswordInput.Clear();
                ShowError(problem! + " Sign in again and click Install, or ask the Admin to update this PC.");
                return;
            }

            if (reply.MustChange)
            {
                Mouse.OverrideCursor = null;
                var nw = new NewPasswordWindow { Owner = this };
                if (nw.ShowDialog() != true)
                {
                    Session.Clear();
                    ShowError("You need to choose a new password to continue.");
                    return;
                }
                Mouse.OverrideCursor = Cursors.Wait;
                var newPassword = nw.NewPassword;
                await Task.Run(() => client.NewPassword(newPassword));
            }

            File.WriteAllText(LastUserFile, slot);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Session.Clear();
            ShowError(ex is Cheque.Data.Remote.ServerException or Cheque.Data.Remote.ServerUnavailableException
                ? ex.Message : "Could not sign in: " + ex.Message);
            if (ex is Cheque.Data.Remote.ServerUnavailableException) OfferServerFix();
        }
        finally
        {
            SetBusy(false);
            UpdateLock();
            PasswordInput.FocusInput();
        }
    }

    private void Forgot_Click(object sender, RoutedEventArgs e)
    {
        if (ServerConnection.IsOn)
        {
            MessageBox.Show(this,
                "This PC uses the data on the main PC (" + ServerConnection.ServerName + ").\n\n" +
                "Accountants: ask the Admin for a temporary password (Users page).\n" +
                "Admin: reset your password with the recovery key on the main PC.",
                "Forgot password", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        new ForgotPasswordWindow { Owner = this }.ShowDialog();
    }

    private void Licences_Click(object sender, RoutedEventArgs e)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");
        if (File.Exists(file))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
        else
            MessageBox.Show("The licence notices file was not found.", "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Information);
    }
}