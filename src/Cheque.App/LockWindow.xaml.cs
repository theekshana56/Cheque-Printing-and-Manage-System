using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.App;

// Covers the whole screen until the person who was signed in types their password again
public partial class LockWindow : Window
{
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _busy;
    private bool _allowClose;

    public LockWindow()
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        WhoText.Text = $"{(Session.Role == "admin" ? "Admin" : "Accountant")} is signed in. Type your password to carry on.";
        _wait.Tick += (_, _) => UpdateWait();
        Closing += (_, e) => { if (!_allowClose) e.Cancel = true; };      // Alt+F4 must not get round the lock
        Loaded += (_, _) => { Activate(); PasswordInput.FocusInput(); UpdateWait(); };
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "\u26A0  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void UpdateWait()
    {
        var left = LoginGuard.SecondsLocked();
        if (left > 0)
        {
            ShowError($"Too many wrong attempts. You can try again in {left} s.");
            UnlockButton.IsEnabled = false;
            if (!_wait.IsEnabled) _wait.Start();
        }
        else
        {
            if (_wait.IsEnabled) { _wait.Stop(); ErrorBanner.Visibility = Visibility.Collapsed; }
            if (!_busy) UnlockButton.IsEnabled = true;
        }
    }

    private void Finish(bool unlocked)
    {
        _allowClose = true;
        DialogResult = unlocked;
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (LoginGuard.SecondsLocked() > 0) { UpdateWait(); return; }

        var password = PasswordInput.Password;
        if (password.Length == 0) { ShowError("Enter your password."); PasswordInput.FocusInput(); return; }

        var user = Session.UserName;
        _busy = true;
        UnlockButton.IsEnabled = false;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            if (ServerConnection.IsOn)
            {
                // The server checks the password and counts wrong attempts for all PCs
                bool right;
                try { right = await Task.Run(() => Accounts.CheckOwnPasswordOnServer(password)); }
                catch (Cheque.Data.Remote.ServerException ex) when (ex is not Cheque.Data.Remote.ServerSignedOutException)
                {
                    PasswordInput.Clear();
                    ShowError(ex.Message);
                    return;
                }
                if (!right)
                {
                    PasswordInput.Clear();
                    ShowError("Wrong password.");
                    return;
                }
                await Task.Run(() => AppAudit.Write("SCREEN_UNLOCKED"));
                Finish(true);
                return;
            }

            var master = await Task.Run(() => KeyVault.UnlockWithPassword(AppPaths.KeyFile, user, password));
            if (master == null)
            {
                LoginGuard.RecordFailure(user);
                PasswordInput.Clear();
                ShowError("Wrong password.");
                return;
            }
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(master);

            var failed = LoginGuard.Pending().Select(f => (f.AtUtc.ToString("o"), f.User)).ToList();
            await Task.Run(() => DatabaseSetup.Audit(AppPaths.DbFile, Session.KeyHex, user, "SCREEN_UNLOCKED", null, failed));
            LoginGuard.Clear();
            Finish(true);
        }
        catch (Exception ex) { ShowError("Could not unlock: " + ex.Message); }
        finally
        {
            _busy = false;
            Mouse.OverrideCursor = null;
            UpdateWait();
            if (!_allowClose) PasswordInput.FocusInput();
        }
    }

    private void SignOut_Click(object sender, RoutedEventArgs e) => Finish(false);
}
