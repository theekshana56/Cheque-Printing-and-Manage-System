using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.Mac.Views;

// Forgot password (the same as Windows): the recovery key opens the company's key file,
// and a new password is set for the Admin or an accountant. Only for a company kept on this Mac.
public partial class ForgotPasswordWindow : Window
{
    public bool Done { get; private set; }

    public ForgotPasswordWindow() : this(null) { }

    public ForgotPasswordWindow(string? preferredUser)
    {
        InitializeComponent();
        try
        {
            var users = KeyVault.ListUsers(MacPaths.KeyFile).OrderBy(u => u.IsAdmin ? 0 : 1).ThenBy(u => u.DisplayName).ToList();
            UserCombo.ItemsSource = users;
            UserCombo.SelectedItem = users.FirstOrDefault(u => u.Name == preferredUser) ?? users.FirstOrDefault();
        }
        catch (Exception ex) { ShowError("Could not read the list of users: " + ex.Message); }
        Opened += (_, _) => { RecoveryBox.Focus(); Validate(); };
    }

    private string New1 => Pw1.Text ?? "";
    private string New2 => Pw2.Text ?? "";

    private bool Validate()
    {
        var longEnough = New1.Length >= 10;
        var match = New1.Length > 0 && New1 == New2;
        PasswordRules.Set(RuleLength, longEnough, "At least 10 characters");
        PasswordRules.Set(RuleMatch, match, "The two passwords match");
        var ok = longEnough && match && (RecoveryBox.Text ?? "").Trim().Length > 0 && UserCombo.SelectedItem is UserAccount;
        ResetButton.IsEnabled = ok;
        return ok;
    }

    private void Field_Changed(object? sender, TextChangedEventArgs e) => Validate();
    private void User_Changed(object? sender, SelectionChangedEventArgs e) => Validate();

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private async void Reset_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (!Validate() || UserCombo.SelectedItem is not UserAccount user) return;

        var slot = user.Name;
        var recoveryKey = (RecoveryBox.Text ?? "").Trim();
        var password = New1;
        var keyFile = MacPaths.KeyFile;
        var dbFile = MacPaths.DbFile;
        var failed = LoginGuard.Pending().Select(f => (f.AtUtc.ToString("o"), f.User)).ToList();

        ResetButton.IsEnabled = CancelButton.IsEnabled = false;
        ResetButton.Content = "Resetting…";
        try
        {
            var ok = await Task.Run(() =>
            {
                var master = KeyVault.UnlockWithRecovery(keyFile, recoveryKey);
                if (master == null) return false;
                try
                {
                    KeyVault.SetPassword(keyFile, slot, password, master);
                    DatabaseSetup.Audit(dbFile, Convert.ToHexString(master), "recovery key",
                        "PASSWORD_RESET_WITH_RECOVERY_KEY", $"Password reset for {slot} (on a Mac)", failed);
                }
                finally { CryptographicOperations.ZeroMemory(master); }
                return true;
            });

            if (!ok)
            {
                ShowError("That recovery key is not correct. Check it and try again.");
                return;
            }

            LoginGuard.Clear();
            Done = true;
            await Dialogs.Info(this, $"The password for {user.DisplayName} is changed. You can sign in now.", "Password reset");
            Close();
        }
        catch (Exception ex) { ShowError("Reset failed: " + ex.Message); }
        finally
        {
            ResetButton.Content = "Reset password";
            CancelButton.IsEnabled = true;
            if (!Done) Validate();
        }
    }
}
