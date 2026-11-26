using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.App;

public partial class ForgotPasswordWindow : Window
{
    private UserPicker? _picker;

    public ForgotPasswordWindow()
    {
        InitializeComponent();
        try { _picker = new UserPicker(AdminRadio, AccountantRadio, AccountantPanel, UserCombo, null); }
        catch { /* the error shows when resetting */ }
        Loaded += (_, _) => { RecoveryBox.Focus(); UpdateState(); };
    }

    private void Role_Changed(object sender, RoutedEventArgs e) => _picker?.Refresh();

    private bool UpdateState()
    {
        var longEnough = NewPw.Password.Length >= 10;
        var match = NewPw.Password.Length > 0 && NewPw.Password == NewPw2.Password;
        UiHelpers.SetRule(RuleLength, longEnough, "At least 10 characters");
        UiHelpers.SetRule(RuleMatch, match, "The two passwords match");

        var ok = longEnough && match && RecoveryBox.Text.Trim().Length > 0;
        if (ResetButton != null) ResetButton.IsEnabled = ok;
        return ok;
    }

    private void Field_Changed(object? sender, EventArgs e)
    {
        if (RuleLength != null) UpdateState();
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void SetBusy(bool busy)
    {
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        ResetButton.Content = busy ? "Resetting…" : "Reset password";
        ResetButton.IsEnabled = !busy && UpdateState();
        CancelButton.IsEnabled = !busy;
        RecoveryBox.IsEnabled = !busy;
        UserPanel.IsEnabled = !busy;
        AccountantPanel.IsEnabled = !busy;
        NewPw.IsEnabled = !busy;
        NewPw2.IsEnabled = !busy;
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (_picker?.Selected is not UserAccount user)
        {
            ShowError("Choose whose password to reset.");
            return;
        }
        var slot = user.Name;
        var recoveryKey = RecoveryBox.Text.Trim();
        var password = NewPw.Password;
        var failed = LoginGuard.Pending().Select(f => (f.AtUtc.ToString("o"), f.User)).ToList();

        SetBusy(true);
        try
        {
            var ok = await Task.Run(() =>
            {
                var master = KeyVault.UnlockWithRecovery(AppPaths.KeyFile, recoveryKey);
                if (master == null) return false;

                KeyVault.SetPassword(AppPaths.KeyFile, slot, password, master);
                DatabaseSetup.Audit(AppPaths.DbFile, Convert.ToHexString(master),
                    "recovery key", "PASSWORD_RESET_WITH_RECOVERY_KEY",
                    $"Password reset for {slot}", failed);
                CryptographicOperations.ZeroMemory(master);
                return true;
            });

            if (!ok)
            {
                ShowError("That recovery key is not correct. Check it and try again.");
                return;
            }

            LoginGuard.Clear();
            MessageBox.Show(this, "Password changed. You can sign in now.", "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (Exception ex) { ShowError("Reset failed: " + ex.Message); }
        finally { SetBusy(false); }
    }
}